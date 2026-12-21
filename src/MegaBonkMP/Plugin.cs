using System.Security.Cryptography;
using Assets.Scripts.Managers;
using BepInEx;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using UnityEngine;

namespace MegaBonkMP;

[BepInPlugin("br.megabonk.coop", "MegaBonk MP", Plugin.ModVersion)]
public sealed class Plugin : BasePlugin
{
    internal const string ModVersion = "1.09";
    const string Binary = "4350A7AE25BA7AEC35677C213FDCEABBB638676BB00AB59131D7D9C37B6E3D9E";
    const string Metadata = "17B506A77616B943B414B9A42D35E3ACBDAF71EEC5DC6C470FC4DA338010D550";
    readonly Harmony patches = new("br.megabonk.coop");

    static string Hash(string path)
    {
        using var stream = File.OpenRead(Path.Combine(Paths.GameRootPath, path));
        using var sha = SHA256.Create();
        return Convert.ToHexString(sha.ComputeHash(stream));
    }

    public override void Load()
    {
        string dll = typeof(Plugin).Assembly.Location;
        if (string.IsNullOrEmpty(dll)) dll = Path.Combine(Paths.PluginPath, "MegaBonkMP", "MegaBonkMP.dll");
        ModUpdate.Watch(dll, ModVersion, message => Log.LogInfo(message));
        if (Hash("GameAssembly.dll") != Binary ||
            Hash(@"Megabonk_Data\il2cpp_data\Metadata\global-metadata.dat") != Metadata)
        {
            Log.LogError("Unsupported game build. Multiplayer disabled.");
            return;
        }
        try
        {
            Coop.Logger = s => Log.LogInfo(s);
            patches.PatchAll(typeof(Plugin).Assembly);
            AddComponent<CoopBehaviour>();
            Log.LogInfo($"Build 21750826: patched {patches.GetPatchedMethods().Count()} methods.");
        }
        catch (Exception ex)
        {
            patches.UnpatchSelf();
            Log.LogError(ex);
        }
    }
}

public sealed class CoopBehaviour : MonoBehaviour
{
    public CoopBehaviour(IntPtr ptr) : base(ptr) { }
    bool expanded = true;
    bool steamReady;
    bool stopped;
    bool inMenu;
    float nextCheck;
    bool checkRoom = Environment.GetCommandLineArgs().Contains("--megabonkmp-test-room")
        || Environment.GetEnvironmentVariable("MEGABONKMP_TEST_ROOM") == "1";
    float checkUntil;
    bool reported;
    bool playing, results;
    bool hostCursor;
    float retryView;

    void Update()
    {
        if (stopped) return;
        try
        {
            if (Time.unscaledTime >= nextCheck)
            {
                nextCheck = Time.unscaledTime + .5f;
                inMenu = MapController.IsMainMenu();
                if (!reported && Time.unscaledTime > 4)
                {
                    reported = true;
                    Coop.Log($"Menu={inMenu}, Steam={SteamManager.IsInitialized()}, diagnostics={checkRoom}");
                }
                if (!steamReady && SteamManager.IsInitialized())
                {
                    Coop.Connect();
                    steamReady = true;
                    Coop.Log("Steam initialized. Co-op menu available.");
                }
            }
            if (!steamReady) return;
            bool hosting = Coop.Room.IsHost && Coop.Room.InLobby && !Coop.ChoosingNow;
            if (!hosting) LobbyPanel.CloseHostMenu();
            else if (Input.GetKeyDown(KeyCode.Escape)) LobbyPanel.ToggleHostMenu();
            if (LobbyPanel.HostMenu)
            {
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
                hostCursor = true;
            }
            else if (hostCursor)
            {
                hostCursor = false;
                ChoiceHooks.RestoreCursor();
            }
            if (Input.GetKeyDown(KeyCode.F6)) expanded = !expanded;
            Coop.Tick(Input.GetKeyDown(KeyCode.F7));
            if (playing != Coop.InStage || results != Coop.Ending)
            {
                LobbyPanel.CloseHostMenu();
                playing = Coop.InStage;
                results = Coop.Ending;
                expanded = !playing || results;
            }
            if (checkRoom && inMenu) CheckPrivateRoom();
        }
        catch (Exception ex) { Stop(ex); }
    }

    void LateUpdate()
    {
        if (stopped || !Coop.InStage || !Coop.Dead || Coop.Ending || Time.unscaledTime < retryView) return;
        try
        {
            int direction = LobbyPanel.HostMenu ? 0 :
                Input.GetKeyDown(KeyCode.LeftArrow) ? -1 : Input.GetKeyDown(KeyCode.RightArrow) ? 1 : 0;
            Coop.Spectate(direction);
        }
        catch (Exception ex)
        {
            // A camera being replaced must not take the host or the room down.
            retryView = Time.unscaledTime + 1;
            Coop.Log("Spectator camera: " + ex.Message);
            Coop.StopSpectating();
        }
    }

    // Explicit, single-account smoke test: no invites or gameplay.
    void CheckPrivateRoom()
    {
        var room = Coop.Room;
        if (checkUntil == 0)
        {
            if (room.InLobby || room.Self == 0) return;
            room.Create(open: false);
            checkUntil = Time.unscaledTime + 35;
        }
        else if (room.IsHost || Time.unscaledTime > checkUntil)
        {
            checkRoom = false;
            Coop.Log($"Lobby test: host={room.IsHost}, members={room.Members.Count()}, status={room.Status}");
            if (room.IsHost)
            {
                try
                {
                    SteamLoopback.Run();
                    Coop.TickBot(toggle: true);
                    Coop.Log($"Test guest connected: {Coop.BotOnline}, Steam members: {room.Occupied}.");
                    Coop.StopBot();
                    // Exercise only the lobby phase change, then leave before
                    // the next Coop.Tick can start gameplay or touch progression.
                    if (room.Members.Count() == 1 && !room.Listed)
                    {
                        ulong lobby = room.LobbyId;
                        bool started = room.StartRun() && room.Running;
                        Coop.Log($"Private solo start: {started}.");
                        room.FinishRun();
                        room.ReturnToLobby();
                        bool reopened = room.LobbyId == lobby && !room.Running && !room.Listed;
                        Coop.Log($"Private rematch: {started && reopened && room.StartRun() && room.Round == 2}.");
                    }
                }
                finally { room.Leave(); }
            }
        }
    }

    [Il2CppInterop.Runtime.Attributes.HideFromIl2Cpp]
    void Stop(Exception ex)
    {
        stopped = true;
        Coop.Log(ex.ToString());
        Coop.Shutdown();
    }

    void OnApplicationQuit() => Coop.Shutdown();

    void OnGUI()
    {
        if (stopped) return;
        var previousMatrix = GUI.matrix;
        try
        {
            // Shown in and out of co-op: it also reports the host going solo.
            if (Coop.ToastVisible) LobbyPanel.DrawToast(Coop.ToastTitle, Coop.ToastBody);
            if (!inMenu && !Coop.Active) return;
            if (Coop.Active) Coop.DrawPlayers();
            if (Coop.InStage)
            {
                if (Coop.Ending && Coop.ReturnSeconds > 0)
                    GUI.Label(new Rect(14, 16, 550, 30), $"Returning to lobby in {Coop.ReturnSeconds}s");
                else if (!Coop.Ending && Coop.Dead) LobbyPanel.DrawSpectator();
                else if (!Coop.Ending) GUI.Label(new Rect(14, 16, 550, 30), Coop.Hud);
                if (Coop.BotOnline)
                    GUI.Label(new Rect(14, 40, 400, 26), "Test Player [BOT] • Online locally • F7");
            }
            if (LobbyPanel.HostMenu && steamReady && Coop.Room.IsHost)
            {
                int others = Coop.Room.Members.Count(id => id != Coop.Room.Self);
                int body = LobbyPanel.HostBody(others);
                float hostScale = Math.Min(Screen.width * .25f / LobbyPanel.Width, Screen.height * .55f / (body + 25));
                if (hostScale <= 0) return;
                var hostOrigin = new Vector3(Mathf.Round(Screen.width * .984f - LobbyPanel.Width * hostScale),
                    Mathf.Round(Screen.height * .09f), 0);
                GUI.matrix = Matrix4x4.TRS(hostOrigin, Quaternion.identity, new Vector3(hostScale, hostScale, 1));
                LobbyPanel.DrawHost(Coop.Room);
                return;
            }
            if (Coop.InStage && !expanded) return;
            // Keep the entire lobby between the currency counter and leaderboard.
            // Transform the buttons and their hit areas together, including when collapsed.
            float scale = Math.Min(Screen.width * .228f / LobbyPanel.Width, Screen.height * .27f / LobbyPanel.MaxHeight);
            if (scale <= 0) return;
            var origin = new Vector3(Mathf.Round(Screen.width * .984f - LobbyPanel.Width * scale),
                Mathf.Round(Screen.height * .09f), 0);
            GUI.matrix = Matrix4x4.TRS(origin, Quaternion.identity, new Vector3(scale, scale, 1));
            LobbyPanel.Draw(steamReady, ref expanded);
        }
        catch (Exception ex) { Stop(ex); }
        finally { GUI.matrix = previousMatrix; }
    }

    void OnDestroy() => LobbyPanel.Dispose();
}
