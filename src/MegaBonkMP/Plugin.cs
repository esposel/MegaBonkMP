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
    internal const string ModVersion = "1.0.0";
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
    bool playing;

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
            if (Input.GetKeyDown(KeyCode.F6)) expanded = !expanded;
            Coop.Tick(inMenu);
            if (playing != Coop.InStage)
            {
                playing = Coop.InStage;
                expanded = !playing;
            }
            if (checkRoom && inMenu) CheckPrivateRoom();
        }
        catch (Exception ex) { Stop(ex); }
    }

    // Explicit, single-account smoke test: never send an invite or start a run.
    void CheckPrivateRoom()
    {
        var room = Coop.Room;
        if (checkUntil == 0)
        {
            if (room.InLobby || room.Self == 0) return;
            room.Create();
            checkUntil = Time.unscaledTime + 35;
        }
        else if (room.IsHost || Time.unscaledTime > checkUntil)
        {
            checkRoom = false;
            Coop.Log($"Lobby test: host={room.IsHost}, members={room.Members.Count()}, status={room.Status}");
            if (room.IsHost)
            {
                try { SteamLoopback.Run(); }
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
        if (stopped || (!inMenu && !Coop.Active)) return;
        var previousMatrix = GUI.matrix;
        try
        {
            if (Coop.Active) Coop.DrawPlayers();
            if (Coop.InStage)
            {
                GUI.Label(new Rect(14, 16, 550, 30), Coop.Hud);
                if (!expanded) return;
            }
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
