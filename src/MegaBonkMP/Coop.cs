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
    internal static string Hud => Dead ? "Eliminated • Waiting for the team" :
        ChoosingNow ? $"Choosing a reward • Protection: {ProtectionLeft:0}s" :
        $"{Room.Members.Count()} players  •  {(IsHost ? "Host" : "Co-op")}  •  F6";
    static bool wasBackground, ending;
    static string? failure;
    static float lastClock;
    static readonly HashSet<ulong> selected = new();
    static readonly Dictionary<ulong, uint> loaded = new();
    static readonly Queue<byte[]> deferred = new();
    static bool sceneReady, waitingForScene;
    static float loadDeadline;
    static float? heldScale;
    static MapSelectionUi? selection;
    static bool launching;
    const byte Selected = 1, BeginMap = 2, StageReady = 3, Resume = 4, Advance = 5,
        Clock = 6, EndRun = 7, Finish = 8;

    internal static void Connect()
    {
        Room = new SteamRoom(Log);
        Room.Packet += Receive;
    }

    static void Begin()
    {
        Isolation.Begin();
        Active = true;
        wasBackground = Application.runInBackground;
        Application.runInBackground = true;
        Notice = "Click Play and choose a character and map.\nEveryone plays on the host's map.";
        selected.Clear();
        Stage = 0;
        ending = false;
        selection = null;
    }

    internal static void Tick(bool menu)
    {
        Room.Tick();
        if (!Active)
        {
            if (Room.Running)
            {
                if (!menu || Isolation.Locked) { Room.Leave(); return; }
                Begin();
            }
            return;
        }
        if (!Room.Running || failure != null)
        {
            Leave(failure ?? "The lobby closed.");
            return;
        }
        if (ending) return;
        if (Stage == 0)
        {
            if (IsHost && selection && Room.Members.All(selected.Contains))
            {
                var config = selection!.runConfig;
                int map = (int)config.mapData.eMap, tier = config.mapTierIndex;
                int seed = System.Random.Shared.Next(1, int.MaxValue);
                Broadcast(BeginMap, w => { w.Write(map); w.Write(tier); w.Write(seed); });
                Launch(map, tier, seed);
            }
            return;
        }
        if (!InStage)
        {
            if (Time.unscaledTime > loadDeadline) Fail("Timed out waiting for players to load.");
            if (waitingForScene && GameManager.Instance && GameManager.Instance.inited &&
                !MapGenerationController.isGenerating && !LoadingScreen.isLoading &&
                GameManager.Instance.player && GameManager.Instance.player.inited)
            {
                waitingForScene = false;
                sceneReady = true;
                heldScale = Time.timeScale;
                Time.timeScale = 0;
                uint signature = WorldHooks.Fingerprint();
                if (IsHost) loaded[Self] = signature;
                else SendHost(StageReady, w => w.Write(signature));
            }
            if (IsHost && sceneReady && Room.Members.All(loaded.ContainsKey))
            {
                if (loaded.Values.Any(x => x != loaded[Self]))
                {
                    Fail("Co-op ended because the maps didn't match.");
                    return;
                }
                OpenStage();
                Broadcast(Resume, _ => { });
                LootHooks.Manifest();
            }
            return;
        }
        TickPlayers();
        Enemies.Tick();
        if (IsHost && Time.unscaledTime > lastClock + 1)
        {
            lastClock = Time.unscaledTime;
            Broadcast(Clock, w => { w.Write(MyTime.stageTimer); w.Write(MyTime.runTimer); }, false);
        }
    }

    internal static bool Select(MapSelectionUi menu)
    {
        if (!Active) return !Isolation.Locked && (Room == null || !Room.InLobby);
        if (launching) return true;
        if (Stage != 0 || selection) return false;
        if (menu.runConfig.challenge != null)
        {
            Notice = "Select a normal run without a challenge.";
            return false;
        }
        selection = menu;
        Notice = "Character confirmed.\nWaiting for other players...";
        if (IsHost) selected.Add(Self);
        else SendHost(Selected, _ => { });
        return false;
    }

    static void Launch(int map, int tier, int seed)
    {
        if (!selection || seed <= 0 || tier is < 0 or > 10) throw new InvalidDataException();
        var data = DataManager.Instance.GetMap((Assets.Scripts._Data.MapsAndStages.EMap)map);
        if (!data) throw new InvalidDataException("Map unavailable.");
        var config = selection!.runConfig;
        config.mapData = data;
        config.mapTierIndex = tier;
        config.stageData = data.stages[0];
        PrepareStage(seed);
        launching = true;
        try { selection.StartMap(); }
        finally { launching = false; selection = null; }
    }

    static void PrepareStage(int seed)
    {
        ClearStage();
        Stage++;
        Seed = seed;
        loadDeadline = Time.unscaledTime + 120;
        Notice = "Syncing the map and waiting for players...";
        Log($"Loading stage {Stage}, seed {seed}.");
    }

    internal static void SceneStarted()
    {
        if (Active && Stage > 0 && !InStage && !sceneReady) waitingForScene = true;
    }

    static void OpenStage()
    {
        ReleaseClock();
        InStage = true;
        Notice = "";
        // Keep world generation deterministic but don't couple the four local rolls.
        var personalSeed = unchecked(Seed ^ (int)Self);
        UnityEngine.Random.InitState(personalSeed);
        Utility.MyRandom.random = new Il2CppSystem.Random(personalSeed);
        if (!IsHost) LootHooks.Manifest();
        while (deferred.TryDequeue(out var packet)) Receive(Host, packet);
        Log($"All players loaded stage {Stage}.");
    }

    static void ReleaseClock()
    {
        if (heldScale is float before && Time.timeScale == 0) Time.timeScale = before;
        heldScale = null;
    }

    internal static bool NextStage(bool final)
    {
        if (!Active || launching) return true;
        if (!IsHost || !InStage) return false;
        int seed = System.Random.Shared.Next(1, int.MaxValue);
        Broadcast(Advance, w => { w.Write(final); w.Write(seed); });
        PrepareStage(seed);
        return true;
    }

    internal static void Fail(string msg)
    {
        failure ??= msg;
        Log(msg);
    }

    static void ClearStage()
    {
        ReleaseClock();
        InStage = sceneReady = waitingForScene = false;
        loaded.Clear();
        deferred.Clear();
        Enemies.Clear();
        ClearPlayers();
        LootHooks.Clear();
    }

    internal static void Leave(string reason)
    {
        bool back = Active && Stage > 0 && !MapController.IsMainMenu();
        if (Active)
        {
            Active = false;
            Application.runInBackground = wasBackground;
            ClearStage();
            Isolation.End();
        }
        Stage = 0;
        failure = null;
        selection = null;
        Notice = reason;
        Room.Leave();
        if (back && TransitionUI.Instance && !TransitionUI.Instance.isTransitioning) TransitionUI.Instance.LoadMenu();
    }

    internal static void Shutdown()
    {
        if (Room == null) return;
        ReleaseClock();
        if (Active) Application.runInBackground = wasBackground;
        Active = false;
        Room.Dispose();
        Room = null!;
    }

    static byte[] Encode(byte kind, Action<BinaryWriter> write)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(Stage);
        writer.Write(kind);
        write(writer);
        return stream.ToArray();
    }

    internal static void Broadcast(byte kind, Action<BinaryWriter> write, bool reliable = true)
    {
        if (!Active || !IsHost) return;
        var bytes = Encode(kind, write);
        foreach (var id in Room.Members)
            if (id != Self) Room.Send(id, bytes, reliable);
    }

    internal static void SendHost(byte kind, Action<BinaryWriter> write, bool reliable = true)
    {
        if (Active && !IsHost) Room.Send(Host, Encode(kind, write), reliable);
    }

    static void Receive(ulong peer, byte[] packet)
    {
        if (!Active || ending || packet.Length < 5 || !Room.Members.Contains(peer) ||
            peer == Self || (!IsHost && peer != Host)) return;
        try
        {
            using var reader = new BinaryReader(new MemoryStream(packet, false));
            if (reader.ReadInt32() != Stage) return;
            byte kind = reader.ReadByte();
            switch (kind)
            {
                case Selected when IsHost && Stage == 0: selected.Add(peer); break;
                case BeginMap when !IsHost && Stage == 0:
                    Launch(reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32());
                    break;
                case StageReady when IsHost && !InStage: loaded[peer] = reader.ReadUInt32(); break;
                case Resume when !IsHost && sceneReady: OpenStage(); break;
                case Advance when !IsHost && InStage:
                    bool final = reader.ReadBoolean();
                    PrepareStage(reader.ReadInt32());
                    launching = true;
                    try { if (final) MapController.LoadFinalStage(); else MapController.LoadNextStage(); }
                    finally { launching = false; }
                    break;
                case Clock when !IsHost && InStage:
                    float stage = reader.ReadSingle(), run = reader.ReadSingle();
                    if (stage is >= 0 and < 1e7f && run is >= 0 and < 1e7f)
                    {
                        if (Math.Abs(MyTime.stageTimer - stage) > .35f) MyTime.stageTimer = stage;
                        if (Math.Abs(MyTime.runTimer - run) > .35f) MyTime.runTimer = run;
                    }
                    break;
                case EndRun when !IsHost: GameOver(); break;
                case Finish when !IsHost: WorldHooks.FinishRun(); break;
                case >= 10 and <= 59:
                    if (!InStage)
                    {
                        if (!IsHost && Stage > 0 && deferred.Count < 512) deferred.Enqueue(packet);
                        return;
                    }
                    if (kind < 20) ReadPlayer(peer, kind, reader);
                    else if (kind < 40) LootHooks.Receive(peer, kind, reader);
                    else Enemies.Receive(peer, kind, reader);
                    break;
            }
        }
        catch (Exception ex)
        {
            Log(ex.ToString());
            Fail("Sync failed. Check the BepInEx log.");
        }
    }

    internal static void NotifyFinish() => Broadcast(Finish, _ => { });
}
