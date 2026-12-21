// Exercise the production Coop.Tick, Select and packet handlers without a
// Unity process. No native Steam callbacks, map generation or combat here.
namespace UnityEngine
{
    internal class Object
    {
        public static implicit operator bool(Object? obj) => obj is not null;
    }
    internal static class Time { public static float unscaledTime, timeScale = 1; }
    internal static class Application { public static bool runInBackground { get; set; } }
    internal static class Random { public static void InitState(int seed) { } }
}

namespace Il2CppSystem { internal record Random(int Seed); }
namespace Utility { internal static class MyRandom { public static Il2CppSystem.Random? random; } }
namespace Assets.Scripts.Utility { internal static class MyTime { public static float stageTimer, runTimer; } }
namespace Assets.Scripts._Data.MapsAndStages { internal enum EMap { Forest, Desert } }

namespace Assets.Scripts.Managers
{
    using Assets.Scripts._Data.MapsAndStages;
    internal sealed class Map(EMap map) : UnityEngine.Object
    {
        public EMap eMap = map;
        public int[] stages = [0];
    }
    internal sealed class DataManager
    {
        public static DataManager Instance { get; } = new();
        public Map GetMap(EMap map) => new(map);
    }
    internal sealed class MapSelectionUi : UnityEngine.Object
    {
        public MapSelectionUi runConfig => this;
        public object? challenge;
        public Map mapData = new(EMap.Forest);
        public int stageData, mapTierIndex;
        public int Starts { get; private set; }
        public void StartMap()
        {
            if (MegaBonkMP.Coop.Select(this)) Starts++;
        }
    }
    internal static class MapController
    {
        public static bool InMenu = true;
        public static bool IsMainMenu() => InMenu;
        public static void LoadNextStage() => MegaBonkMP.Coop.SceneStarted();
        public static void LoadFinalStage() => MegaBonkMP.Coop.SceneStarted();
    }
    internal sealed class GameManager : UnityEngine.Object
    {
        public static GameManager Instance { get; } = new();
        public GameManager player => this;
        public bool inited => true;
        public void OnDied() { }
    }
    internal static class MapGenerationController { public static bool isGenerating => false; }
    internal static class LoadingScreen { public static bool isLoading => false; }
    internal sealed class TransitionUI : UnityEngine.Object
    {
        public static TransitionUI Instance { get; } = new();
        public bool isTransitioning { get; set; }
        public void LoadMenu()
        {
            MegaBonkMP.Coop.ReturnToLobby();
            MapController.InMenu = true;
        }
    }
}

namespace MegaBonkMP
{
    internal sealed class SteamRoom
    {
        public SteamRoom(Action<string> log) { }
        public ulong Self = 1;
        public ulong Host => 1;
        public bool IsHost => InLobby && Self == Host;
        public int Occupied => Members.Length;
        public ulong LobbyId => InLobby ? 123UL : 0UL;
        readonly LobbyCycle cycle = new();
        public bool Running => cycle.Running;
        public uint Round => cycle.Round;
        public bool InLobby = true, Connected = true;
        public string? Ejected { get; set; }
        public string Status => "Closed";
        public ulong[] Members = [1, 2, 3, 4];
        public event Action<ulong, byte[]>? Packet;
        public Func<bool>? CanTakeOver;
        public string Name(ulong id) => id.ToString();
        public List<(ulong Peer, byte[] Bytes)> Sent { get; } = new();
        public void Deliver(ulong peer, byte[] data) => Packet?.Invoke(peer, data);
        public bool Linked(ulong id) => Connected && Members.Contains(id);
        public bool StartRun() => IsHost && !Running && cycle.Observe(cycle.NextPhase, true);
        public void Observe(string phase) => cycle.Observe(phase, Connected, Coop.InStage);
        public void ReturnToLobby() => cycle.Return();
        public bool Send(ulong id, byte[] data, bool reliable)
        {
            if (!Linked(id)) return false;
            Sent.Add((id, data));
            return true;
        }
        public void Tick() { }
        public void FinishRun() { }
        public void Leave()
        {
            cycle.Clear();
            InLobby = false;
        }
        public void Dispose() { }
    }

    internal static class SteamLoopback
    {
        internal sealed class Pair : IDisposable
        {
            internal static int Open { get; private set; }
            public Pair() => Open++;
            public void Dispose() => Open--;
            // A connected socket pair delivers exactly what was sent.
            internal byte[] ToHost(byte[] data, bool reliable = false) => data;
            internal byte[] ToPeer(byte[] data, bool reliable) => data;
        }
    }

    internal static partial class Coop
    {
        internal static bool BotVisible { get; private set; }
        // The bot's body appears once the host has admitted it (Resume).
        static void UpdateBotAvatar() => BotVisible = true;
        static readonly System.Random botRoute = new(7);
        const byte Position = 10, Choice = 11, Death = 12, Door = 13;
        static readonly Dictionary<ulong, object> targets = new();
        static readonly HashSet<ulong> dead = new();
        static void ClearBotAvatar() => BotVisible = false;
        static bool Dead => false;
        static bool ChoosingNow => false;
        static float ProtectionLeft => 0;
        static void RemovePlayer(ulong id) { }
        static readonly HashSet<ulong> crossing = new();
        internal static void StopSpectating() { }
        static void RememberSurvivors() { }
        static void ClearPlayers(bool newRun) => ClearBotAvatar();
        static void TickPlayers() { }
        static void ReadPlayer(ulong peer, byte kind, BinaryReader reader) { }
        static void SendPlayerState(ulong peer) { }
    }
    internal static class WorldHooks
    {
        public static uint Fingerprint() => 42;
        public static void FinishRun() { }
    }
    internal static class Isolation
    {
        public static bool Locked { get; set; }
        public static void Begin() => Locked = true;
        public static void End() { }
    }
    internal static class LootHooks
    {
        public static void SendManifest(ulong peer) => Coop.SendGuest(peer, 23, _ => { });
        public static void Manifest() { }
        public static void Clear() { }
        public static void Receive(ulong peer, byte kind, BinaryReader r) { }
        public static void TakeOver() { }
    }
    internal static class Enemies
    {
        public static void Clear() { }
        public static void Tick() { }
        public static void RefreshSpawns() { }
        public static void Adopt() { }
        public static void DropReplicas() { }
        public static void Receive(ulong peer, byte kind, BinaryReader r) { }
    }
}
