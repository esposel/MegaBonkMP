using Assets.Scripts.Managers;
using Assets.Scripts.MapGeneration;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MegaBonkMP;

[HarmonyPatch]
internal static class WorldHooks
{
    [HarmonyPrefix, HarmonyPatch(typeof(MapSelectionUi), nameof(MapSelectionUi.StartMap))]
    static bool StartMap(MapSelectionUi __instance) => Coop.Select(__instance);

    [HarmonyPrefix, HarmonyPatch(typeof(MapController), nameof(MapController.RestartRun))]
    static bool Restart()
    {
        if (!Coop.Active) return !Isolation.Locked;
        // Native restart would load a local map without syncing a new run.
        Coop.RequestMenu();
        return false;
    }

    [HarmonyPostfix, HarmonyPatch(typeof(GameManager), nameof(GameManager.Start))]
    static void EnterScene() => Coop.SceneStarted();

    [HarmonyPrefix, HarmonyPatch(typeof(TransitionUI), nameof(TransitionUI.LoadMenu))]
    static void ReturnToMenu() => Coop.ReturnToLobby();

    [HarmonyPrefix, HarmonyPatch(typeof(GameManager), nameof(GameManager.OnDied))]
    static bool Death()
    {
        if (!Coop.Active || Coop.Ending) return true;
        Coop.PlayerDied();
        return false;
    }

    [HarmonyPrefix, HarmonyPatch(typeof(MapController), nameof(MapController.LoadNextStage))]
    static bool Next() => Coop.NextStage(false);

    [HarmonyPrefix, HarmonyPatch(typeof(MapController), nameof(MapController.LoadFinalStage))]
    static bool Final() => Coop.NextStage(true);

    static void ResetRandom(int offset)
    {
        if (!Coop.Active || Coop.Stage == 0) return;
        int seed = Coop.Seed ^ offset;
        UnityEngine.Random.InitState(seed);
        Utility.MyRandom.random = new Il2CppSystem.Random(seed);
    }

    [HarmonyPrefix, HarmonyPatch(typeof(MapGenerationController), nameof(MapGenerationController.Awake))]
    static void SeedMap(MapGenerationController __instance)
    {
        if (!Coop.Active) return;
        __instance.testSeed = MapGenerationController.mapSeed = Coop.Seed;
        ResetRandom(0);
    }

    [HarmonyPrefix, HarmonyPatch(typeof(ProceduralTileGeneration), nameof(ProceduralTileGeneration.Generate))]
    static void SeedTiles(ProceduralTileGeneration __instance, ref bool __3)
    {
        if (!Coop.Active) return;
        __instance.debugSeed = Coop.Seed;
        __3 = true;
        ResetRandom(1);
    }

    [HarmonyPrefix, HarmonyPatch(typeof(MapGenerator), nameof(MapGenerator.GenerateMap), typeof(MapData), typeof(StageData), typeof(int))]
    static void SeedTerrain(ref int __2)
    {
        if (!Coop.Active) return;
        __2 = MapGenerationController.mapSeed = Coop.Seed;
        ResetRandom(2);
    }

    [HarmonyPrefix, HarmonyPatch(typeof(MapGenerator), nameof(MapGenerator.GenerateMap), typeof(int))]
    static void SeedNoise(ref int __0)
    {
        if (Coop.Active) __0 = Coop.Seed;
    }

    [HarmonyPrefix, HarmonyPatch(typeof(RsgController), nameof(RsgController.Generate))]
    static void SeedCrypt(ref int __0)
    {
        if (Coop.Active) __0 = Coop.Seed;
    }

    [HarmonyPrefix, HarmonyPatch(typeof(GenerateTileObjects), nameof(GenerateTileObjects.Generate))]
    static void SeedObjects() => ResetRandom(3);

    [HarmonyPrefix, HarmonyPatch(typeof(SpawnInteractables), nameof(SpawnInteractables.SpawnChests))]
    static void SeedChests() => ResetRandom(4);

    [HarmonyPrefix, HarmonyPatch(typeof(RandomObjectPlacer), nameof(RandomObjectPlacer.GenerateInteractables))]
    static void SeedPlacements() => ResetRandom(5);

    // Compare geometry before releasing the stage. Never use Unity instance IDs
    // or randomized .NET string hashes as a common network identity.
    internal static uint Fingerprint()
    {
        uint hash = 2166136261;
        void Add(int v) => hash = unchecked((hash ^ (uint)v) * 16777619);
        void Point(Vector3 p)
        {
            Add(Mathf.RoundToInt(p.x * 10)); Add(Mathf.RoundToInt(p.y * 10)); Add(Mathf.RoundToInt(p.z * 10));
        }
        Add((int)MapController.currentMap.eMap);
        Add(MapController.GetStageIndex());
        Point(MapInfo.mapSize);
        Point(MapGenerationController.tileSpawnPosition);
        foreach (var p in Object.FindObjectsOfType<InteractableBossSpawner>()
                     .Select(x => x.transform.position).OrderBy(p => p.x).ThenBy(p => p.z)) Point(p);
        foreach (var tileGen in Object.FindObjectsOfType<ProceduralTileGeneration>())
        {
            var parent = tileGen.tilesParent;
            if (!parent) continue;
            for (int i = 0; i < parent.transform.childCount; i++) Point(parent.transform.GetChild(i).position);
        }
        return hash;
    }

    [HarmonyPrefix, HarmonyPatch(typeof(InteractableBossSpawner), nameof(InteractableBossSpawner.Interact))]
    static bool Boss() => AllowDoor(0);

    [HarmonyPrefix, HarmonyPatch(typeof(InteractableBossSpawnerFinal), nameof(InteractableBossSpawnerFinal.Interact))]
    static bool LastBoss() => AllowDoor(1);

    [HarmonyPrefix, HarmonyPatch(typeof(InteractablePortal), nameof(InteractablePortal.Interact))]
    static bool Portal() => AllowDoor(2);

    [HarmonyPrefix, HarmonyPatch(typeof(InteractablePortalFinal), nameof(InteractablePortalFinal.Interact))]
    static bool Victory() => AllowDoor(3);

    [HarmonyPostfix, HarmonyPatch(typeof(InteractablePortalFinal), nameof(InteractablePortalFinal.Interact))]
    static void VictoryResult(bool __result)
    {
        if (Coop.Active && Coop.IsHost && __result) Coop.NotifyFinish();
    }

    static bool throughHost;
    static bool AllowDoor(byte type)
    {
        if (!Coop.Active || throughHost) return true;
        if (!Coop.InStage || Coop.Dead || Coop.ChoosingNow) return false;
        if (Coop.IsHost) return true;
        Coop.RequestDoor(type);
        return false;
    }

    internal static void UseDoor(byte type, Vector3 position)
    {
        BaseInteractable? door = type switch {
            0 => Object.FindObjectsOfType<InteractableBossSpawner>().OrderBy(x => (x.transform.position - position).sqrMagnitude).FirstOrDefault(),
            1 => Object.FindObjectOfType<InteractableBossSpawnerFinal>(),
            2 => Object.FindObjectOfType<InteractablePortal>(),
            3 => Object.FindObjectOfType<InteractablePortalFinal>(),
            _ => null
        };
        if (door && (door!.transform.position - position).sqrMagnitude <= 100) Activate(door);
    }

    internal static void FinishRun()
    {
        var portal = Object.FindObjectOfType<InteractablePortalFinal>();
        if (portal) Activate(portal);
        else Coop.RequestMenu();
    }

    static void Activate(BaseInteractable door)
    {
        throughHost = true;
        try { door.Interact(); }
        finally { throughHost = false; }
    }
}
