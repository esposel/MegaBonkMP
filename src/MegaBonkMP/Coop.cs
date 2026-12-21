using Assets.Scripts.Managers;
using Assets.Scripts.Utility;
using UnityEngine;

namespace MegaBonkMP;

internal static partial class Coop
{
    internal static Action<string> Logger = _ => { };
    internal static void Log(string msg) => Logger(msg);
    internal static SteamRoom Room { get; private set; } = null!;
    internal static ulong Self => Room.Self;
    internal static ulong Host => Room.Host;
    internal static bool IsHost => Room.IsHost;
    internal static bool Active { get; private set; }
    internal static bool InStage { get; private set; }
    internal static int Stage { get; private set; }
    internal static int Seed { get; private set; }
    internal static string Notice = "";
    internal static string Hud => ChoosingNow ? $"Choosing a reward • Protection: {ProtectionLeft:0}s" :
        $"{Room.Occupied + (BotOnline && IsHost ? 1 : 0)}/4 players  •  {(IsHost ? "Host" : "Co-op")}  •  F6";
    static bool? wasBackground;
    static bool ending, menuPending;
    internal static bool Ending => ending;
    static bool hadTeammates;
    // Whether this machine hosts the current run. Room.IsHost turns false as soon
    // as the lobby is gone, which is exactly when the host must keep playing.
    static bool hosting;
    // The run's current host, to notice Steam handing the lobby to someone else.
    static ulong runHost;
    // A guest that stops hearing from its host freezes and asks to rejoin.
    // Then the host comes back, another guest takes over, or it plays solo.
    static float hostHeard;
    static bool rejoining;
    const float HostSilence = 5, HostWait = 45;
    static string toastTitle = "", toastBody = "";
    static float toastUntil;
    internal static bool ToastVisible => toastUntil > Time.unscaledTime;
    internal static string ToastTitle => toastTitle;
    internal static string ToastBody => toastBody;
    static float returnAt;
    internal static int ReturnSeconds => returnAt > 0 ? Math.Max(0, (int)Math.Ceiling(returnAt - Time.unscaledTime)) : 0;
    static uint round;
    static string? failure;
    static float lastClock, nextRequest;
    static readonly RunSync run = new();
    static uint signature;
    static bool sceneReady, waitingForScene;
    static float loadDeadline;
    static float? heldScale;
    static MapSelectionUi? selection;
    static ulong queuedLobby;
    static bool launching;
    const byte Selected = 1, BeginMap = 2, StageReady = 3, Resume = 4, Advance = 5,
        Clock = 6, EndRun = 7, Finish = 8, MapMismatch = 9, Removal = 14, Retired = 15;
    const int HeaderSize = sizeof(uint) + sizeof(int) + sizeof(byte);
    static int liveMap, liveTier;

    internal static void Connect()
    {
        Room = new SteamRoom(Log);
        Room.Packet += Receive;
        Room.CanTakeOver = () => Active && !ending && Stage > 0 && sceneReady;
    }

    static void LobbyBackground(bool needed)
    {
        if (needed && wasBackground == null)
        {
            wasBackground = Application.runInBackground;
            Application.runInBackground = true;
        }
        else if (!needed && wasBackground is bool previous)
        {
            Application.runInBackground = previous;
            wasBackground = null;
        }
    }

    static void Begin()
    {
        Isolation.Begin();
        round = Room.Round;
        Active = true;
        hosting = IsHost;
        runHost = Room.Host;
        LobbyBackground(true);
        Notice = "Click Play and choose a character and map.\nEveryone plays on the host's map.";
        if (queuedLobby != Room.LobbyId || IsHost) selection = null;
        queuedLobby = 0;
        if (selection) Notice = "Character confirmed.\nWaiting for the host's map.";
    }

    internal static void Tick(bool toggleBot = false)
    {
        Room.Tick();
        LobbyBackground(Room.InLobby);
        TickBot(toggleBot);
        if (queuedLobby != 0 && queuedLobby != Room.LobbyId)
        {
            queuedLobby = 0;
            selection = null;
            Notice = "";
        }
        if (Room.Ejected is string ejected)
        {
            Room.Ejected = null;
            Leave(ejected);
            return;
        }
        if (Active && (!Room.InLobby || failure != null))
        {
            // A Steam outage, a lost lobby or a lost host never ends a run in progress.
            if (Stage > 0) ContinueSolo(failure ?? Room.Status);
            else Leave(failure ?? Room.Status);
            return;
        }
        if (Active && runHost != 0 && Room.Host != runHost) HostChanged(runHost);
        // The host may have started again before Steam delivered the lobby update.
        if (Active && (!Room.Running || Room.Round != round))
        {
            menuPending |= Stage > 0;
            ResetRun();
        }
        if (menuPending)
        {
            TryLoadMenu();
            return;
        }
        if (!Active)
        {
            if (Room.Running) Begin();
            return;
        }
        if (ending)
        {
            if (returnAt > 0 && Time.unscaledTime >= returnAt) RequestMenu();
            return;
        }
        if (Stage == 0)
        {
            if (!selection) return;
            if (IsHost)
            {
                var config = selection!.runConfig;
                liveMap = (int)config.mapData.eMap;
                liveTier = config.mapTierIndex;
                Launch(liveMap, liveTier, System.Random.Shared.Next(1, int.MaxValue));
            }
            else if (RequestDue()) SendHost(Selected, _ => { });
            return;
        }
        if (!InStage)
        {
            if (Time.unscaledTime > loadDeadline)
            {
                Fail(rejoining ? "The host stopped responding." : "Stage synchronization timed out.");
                return;
            }
            if (waitingForScene && GameManager.Instance && GameManager.Instance.inited &&
                !MapGenerationController.isGenerating && !LoadingScreen.isLoading &&
                GameManager.Instance.player && GameManager.Instance.player.inited)
            {
                waitingForScene = false;
                sceneReady = true;
                signature = WorldHooks.Fingerprint();
                if (IsHost)
                {
                    run.Open(signature);
                    OpenStage();
                    return;
                }
                heldScale = Time.timeScale;
                Time.timeScale = 0;
            }
            if (sceneReady && !IsHost && RequestDue()) SendHost(StageReady, w => w.Write(signature));
            return;
        }
        if (!IsHost && Time.unscaledTime - hostHeard > HostSilence)
        {
            LoseHost();
            return;
        }
        TickPlayers();
        if (!Active || ending) return;
        Enemies.Tick();
        if (IsHost && Time.unscaledTime > lastClock + 1)
        {
            lastClock = Time.unscaledTime;
            Broadcast(Clock, w => { w.Write(MyTime.stageTimer); w.Write(MyTime.runTimer); }, false);
        }
    }

    // Requests are idempotent. Neither Steam member data nor the P2P hello
    // is guaranteed to arrive before the host clicks CONFIRM.
    static bool RequestDue()
    {
        if (Time.unscaledTime < nextRequest || !Room.Linked(Host)) return false;
        nextRequest = Time.unscaledTime + 1;
        return true;
    }

    internal static bool Select(MapSelectionUi menu)
    {
        if (launching) return true;
        if (!Active && (Room == null || !Room.InLobby)) return !Isolation.Locked;
        if (menuPending || Stage != 0 || (Active && selection)) return false;
        if (menu.runConfig.challenge != null)
        {
            Notice = "Select a normal run without a challenge.";
            return false;
        }
        if (!Active)
        {
            if (!Room.IsHost && !Room.Running)
            {
                queuedLobby = Room.LobbyId;
                selection = menu;
                Notice = "Character confirmed.\nWaiting for the host to start.";
                return false;
            }
            if (Room.IsHost && !Room.Running && !Room.StartRun())
            {
                Notice = "Could not start the run.";
                return false;
            }
            Begin();
        }
        selection = menu;
        Notice = IsHost ? "Character confirmed." : "Character confirmed.\nWaiting for the host's map.";
        return false;
    }

    static void Launch(int map, int tier, int seed)
    {
        if (!selection || seed <= 0 || tier is < 0 or > 10) throw new InvalidDataException();
        var data = DataManager.Instance.GetMap((Assets.Scripts._Data.MapsAndStages.EMap)map);
        if (!data) throw new InvalidDataException("Map unavailable.");
        liveMap = map;
        liveTier = tier;
        var config = selection!.runConfig;
        config.mapData = data;
        config.mapTierIndex = tier;
        config.stageData = data.stages[0];
        PrepareStage(seed);
        launching = true;
        try { selection.StartMap(); }
        finally { launching = false; selection = null; }
    }

    static void PrepareStage(int seed, bool final = false)
    {
        if (seed <= 0) throw new InvalidDataException("Invalid stage seed.");
        ClearStage();
        Stage++;
        Seed = seed;
        // Guests record the path too, in case they have to take over the run.
        run.Load(seed, final);
        nextRequest = 0;
        loadDeadline = Time.unscaledTime + 120;
        Notice = $"Loading stage {Stage}...";
        Log($"Loading stage {Stage}, seed {seed}.");
    }

    static void SyncGuest(ulong peer, int stage, uint fingerprint)
    {
        switch (run.Ready(peer, stage, fingerprint, out var next))
        {
            case RunSync.Reply.Advance:
                SendTo(peer, Encode(stage, Advance, w => { w.Write(next.Final); w.Write(next.Seed); }), true);
                break;
            case RunSync.Reply.Mismatch:
                SendTo(peer, Encode(MapMismatch, _ => { }), true);
                Log($"Guest map mismatch on stage {Stage}.");
                break;
            case RunSync.Reply.Resume:
                if (!SendResume(peer)) return;
                run.Admit(peer);
                hadTeammates = true;
                LootHooks.SendManifest(peer);
                SendPlayerState(peer);
                Enemies.RefreshSpawns();
                Log($"Guest synchronized on stage {Stage}.");
                break;
            case RunSync.Reply.AlreadyPlaying:
                // A guest that lost contact asks again; it already has the world.
                SendResume(peer);
                break;
        }
    }

    static bool SendResume(ulong peer) =>
        SendTo(peer, Encode(Resume, w => { w.Write(MyTime.stageTimer); w.Write(MyTime.runTimer); }), true);

    internal static void SceneStarted()
    {
        if (Active && Stage > 0 && !InStage && !sceneReady) waitingForScene = true;
    }

    static void OpenStage()
    {
        ReleaseClock();
        InStage = true;
        hostHeard = Time.unscaledTime;
        Notice = "";
        // Keep world generation deterministic but don't couple the four local rolls.
        var personalSeed = unchecked(Seed ^ (int)Self);
        UnityEngine.Random.InitState(personalSeed);
        Utility.MyRandom.random = new Il2CppSystem.Random(personalSeed);
        LootHooks.Manifest();
        Log($"Stage {Stage} ready.");
    }

    static void ReleaseClock()
    {
        if (heldScale is float before && Time.timeScale == 0) Time.timeScale = before;
        heldScale = null;
    }

    internal static bool NextStage(bool final)
    {
        if (!Active || launching) return true;
        if (!IsHost || !InStage || ending) return false;
        int seed = System.Random.Shared.Next(1, int.MaxValue);
        RememberSurvivors();
        Broadcast(Advance, w => { w.Write(final); w.Write(seed); });
        PrepareStage(seed, final);
        return true;
    }

    internal static void Fail(string msg)
    {
        failure ??= msg;
        Log(msg);
    }

    static void ClearStage(bool newRun = false)
    {
        ReleaseClock();
        InStage = sceneReady = waitingForScene = rejoining = false;
        Enemies.Clear();
        ClearPlayers(newRun);
        LootHooks.Clear();
    }

    static void ResetRun()
    {
        Active = false;
        ClearStage(newRun: true);
        ending = hadTeammates = hosting = false;
        runHost = 0;
        returnAt = 0;
        Stage = Seed = liveMap = liveTier = 0;
        signature = round = 0;
        loadDeadline = nextRequest = lastClock = 0;
        run.Reset();
        failure = null;
        queuedLobby = 0;
        selection = null;
        Notice = "";
    }

    // Called by the game's LoadMenu prefix. Only the host reopens the lobby.
    internal static void ReturnToLobby()
    {
        menuPending = false;
        if (!Active) return;
        if (Room.Running && Room.Round == round)
        {
            if (!IsHost && !ending && Stage > 0) SendHost(Retired, _ => { });
            Room.ReturnToLobby();
        }
        ResetRun();
        if (!Room.InLobby) Notice = Room.Status;
    }

    internal static void RequestMenu()
    {
        menuPending = true;
        TryLoadMenu();
    }

    static void TryLoadMenu()
    {
        if (MapController.IsMainMenu()) ReturnToLobby();
        else if (TransitionUI.Instance && !TransitionUI.Instance.isTransitioning && !LoadingScreen.isLoading)
            TransitionUI.Instance.LoadMenu();
    }

    internal static void Leave(string reason)
    {
        StopBot();
        bool back = Active && Stage > 0;
        if (Active) Isolation.End();
        ResetRun();
        LobbyBackground(false);
        Notice = reason;
        Room.Leave();
        if (back) RequestMenu();
    }

    internal static void Announce(string title, string body = "", float seconds = 8)
    {
        toastTitle = title;
        toastBody = body;
        toastUntil = Time.unscaledTime + seconds;
        Log(body.Length == 0 ? title : $"{title} {body.Replace('\n', ' ')}");
    }

    // Keep the current scene: no menu load, no stage reload. A guest's mirrored
    // enemies become ordinary local enemies, so its world keeps running too.
    static void ContinueSolo(string reason)
    {
        bool wasDead = Dead && !ending;
        bool hadOthers = hadTeammates || BotOnline || !hosting;
        foreach (ulong id in run) hadOthers |= id != Self;
        Log($"Run continues solo on stage {Stage} ({reason}).");
        if (!IsHost && Room.InLobby) SendHost(Retired, _ => { });
        StopBot();
        if (Active) Isolation.End();
        Enemies.Adopt();
        ResetRun();
        LobbyBackground(false);
        Room.Leave();
        Notice = reason;
        Announce(hadOthers ? "CONNECTION LOST • PLAYING SOLO" : "CONNECTION LOST",
            (hadOthers ? "The other players were disconnected. " : "") +
            $"Your run continues.\n{reason}", 10);
        // A dead host was spectating. Without teammates the run ends normally.
        if (wasDead && GameManager.Instance) GameManager.Instance.OnDied();
    }

    static void LoseHost()
    {
        Log($"No packets from the host for {HostSilence:0}s on stage {Stage}.");
        StopSpectating();
        InStage = false;
        rejoining = true;
        nextRequest = 0;
        loadDeadline = Time.unscaledTime + HostWait;
        heldScale = Time.timeScale;
        Time.timeScale = 0;
        Announce("HOST NOT RESPONDING", $"Game paused. Waiting for the host or a new host (up to {HostWait:0}s).\n" +
            "If nobody takes over, you keep playing solo.", HostWait);
    }

    static void Rejoined(string message)
    {
        rejoining = false;
        ReleaseClock();
        InStage = true;
        hostHeard = Time.unscaledTime;
        Notice = "";
        Announce("CONNECTION RESTORED", message, 5);
    }

    // Steam handed the lobby to another member after the host left it.
    static void HostChanged(ulong previous)
    {
        runHost = Room.Host;
        hosting = IsHost;
        StopSpectating();
        run.Remove(previous);
        RemovePlayer(previous);
        if (Stage == 0)
        {
            Announce("HOST CHANGED", $"{NameOf(Room.Host)} is the new host.");
            return;
        }
        if (IsHost)
        {
            if (sceneReady) TakeOver(previous);
            else Fail("The host left while the stage was loading.");
        }
        else
        {
            // The old host's enemy ids mean nothing to the new host; it sends its own.
            Enemies.DropReplicas();
            hostHeard = Time.unscaledTime;
            if (rejoining && sceneReady) Rejoined($"{NameOf(Room.Host)} is the new host. The run continues.");
            else Announce("HOST CHANGED", $"{NameOf(Room.Host)} is the new host. The run continues.");
        }
    }

    // This guest becomes the authority for the world it already has loaded.
    static void TakeOver(ulong previous)
    {
        Log($"Taking over the run on stage {Stage} from {previous}.");
        if (rejoining) { rejoining = false; ReleaseClock(); }
        InStage = true;
        Enemies.Adopt();
        LootHooks.TakeOver();
        run.Open(signature);
        int admitted = 0;
        foreach (ulong id in Room.Members)
        {
            if (id == Self || id == previous || !(targets.ContainsKey(id) || dead.Contains(id))) continue;
            run.Admit(id);
            SendResume(id);
            admitted++;
        }
        hadTeammates |= admitted > 0;
        lastClock = 0;
        Announce("YOU ARE NOW THE HOST", "The previous host disconnected. The run continues.");
    }

    internal static void Shutdown()
    {
        if (Room == null) return;
        StopSpectating();
        StopBot();
        ReleaseClock();
        LobbyBackground(false);
        Active = false;
        Room.Dispose();
        Room = null!;
    }

    static byte[] Encode(byte kind, Action<BinaryWriter> write) => Encode(Stage, kind, write);

    static byte[] Encode(int stage, byte kind, Action<BinaryWriter> write)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(round);
        writer.Write(stage);
        writer.Write(kind);
        write(writer);
        return stream.ToArray();
    }

    internal static void Broadcast(byte kind, Action<BinaryWriter> write, bool reliable = true)
    {
        if (!Active || !IsHost) return;
        var bytes = Encode(kind, write);
        foreach (var id in run) SendTo(id, bytes, reliable);
    }

    internal static void SendGuest(ulong id, byte kind, Action<BinaryWriter> write) =>
        SendTo(id, Encode(kind, write), true);

    internal static void SendHost(byte kind, Action<BinaryWriter> write, bool reliable = true)
    {
        if (Active && !IsHost) Room.Send(Host, Encode(kind, write), reliable);
    }

    static void Receive(ulong peer, byte[] packet)
    {
        if (!Active || ending || !Room.Running || Room.Round != round || packet.Length < HeaderSize ||
            !IsMember(peer) || peer == Self || (!IsHost && peer != Host)) return;
        try
        {
            using var reader = new BinaryReader(new MemoryStream(packet, false));
            if (reader.ReadUInt32() != round) return;
            int packetStage = reader.ReadInt32();
            byte kind = reader.ReadByte();
            if (!IsHost) hostHeard = Time.unscaledTime;
            if (IsHost)
            {
                if (kind == Selected && packetStage == 0 && Stage > 0 && !run.Playing(peer))
                {
                    SendTo(peer, Encode(0, BeginMap, w =>
                    {
                        w.Write(liveMap); w.Write(liveTier); w.Write(run.FirstSeed);
                    }), true);
                    return;
                }
                if (kind == StageReady && packet.Length == HeaderSize + sizeof(uint))
                {
                    SyncGuest(peer, packetStage, reader.ReadUInt32());
                    return;
                }
                if (kind == Retired && (run.Playing(peer) || crossing.Contains(peer)))
                {
                    run.Remove(peer);
                    RemovePlayer(peer);
                    Announce($"{NameOf(peer)} left the run.");
                    Broadcast(Retired, w => w.Write(peer));
                    return;
                }
                if (!run.Playing(peer)) return;
            }
            if (packetStage != Stage && kind is not (Removal or EndRun or Finish)) return;
            switch (kind)
            {
                case BeginMap when !IsHost && Stage == 0 && selection:
                    Launch(reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32());
                    break;
                case MapMismatch when !IsHost && !InStage:
                    Fail("Map mismatch. Check game and mod versions.");
                    break;
                case Resume when !IsHost && sceneReady && !InStage:
                    MyTime.stageTimer = reader.ReadSingle();
                    MyTime.runTimer = reader.ReadSingle();
                    if (rejoining) Rejoined("Back in sync with the host.");
                    else OpenStage();
                    break;
                case Advance when !IsHost && sceneReady:
                    bool final = reader.ReadBoolean();
                    PrepareStage(reader.ReadInt32(), final);
                    launching = true;
                    try { if (final) MapController.LoadFinalStage(); else MapController.LoadNextStage(); }
                    finally { launching = false; }
                    break;
                case Clock when !IsHost && InStage:
                    float stage = reader.ReadSingle(), elapsed = reader.ReadSingle();
                    if (stage is >= 0 and < 1e7f && elapsed is >= 0 and < 1e7f)
                    {
                        if (Math.Abs(MyTime.stageTimer - stage) > .35f) MyTime.stageTimer = stage;
                        if (Math.Abs(MyTime.runTimer - elapsed) > .35f) MyTime.runTimer = elapsed;
                    }
                    break;
                case EndRun when !IsHost: GameOver(); break;
                case Finish when !IsHost:
                    ending = true;
                    StopSpectating();
                    WorldHooks.FinishRun();
                    break;
                case Removal when !IsHost && peer == Host:
                    Leave(reader.ReadByte() == 2 ? "You were banned by the host." : "You were kicked by the host.");
                    break;
                case >= 10 and <= 59 when InStage:
                    if (kind < 20) ReadPlayer(peer, kind, reader);
                    else if (kind < 40) LootHooks.Receive(peer, kind, reader);
                    else Enemies.Receive(peer, kind, reader);
                    break;
            }
        }
        catch (Exception ex)
        {
            Log(ex.ToString());
            if (!IsHost) Fail("Sync failed. Check the BepInEx log.");
        }
    }

    internal static void GameOver()
    {
        if (!Active || ending) return;
        ending = true;
        StopSpectating();
        if (IsHost)
        {
            if (hadTeammates) returnAt = Time.unscaledTime + 12;
            Broadcast(EndRun, _ => { });
            Room.FinishRun();
        }
        if (GameManager.Instance) GameManager.Instance.OnDied();
    }

    internal static void NotifyFinish()
    {
        if (ending) return;
        ending = true;
        StopSpectating();
        Broadcast(Finish, _ => { });
        Room.FinishRun();
    }

    internal static void NotifyRemoval(ulong id, bool ban)
    {
        if (Active && IsHost && id != Self)
            SendTo(id, Encode(Removal, w => w.Write(ban ? (byte)2 : (byte)1)), true);
    }
}
