using System.Reflection;
using Assets.Scripts.Saves___Serialization.Progression.Stats;
using Assets.Scripts.Saves___Serialization.Progression.Unlocks;
using Assets.Scripts.Steam;
using HarmonyLib;
using Steamworks;

namespace MegaBonkMP;

[HarmonyPatch]
internal static class Isolation
{
    // The game keeps mutable save objects, stat trackers and deferred uploads alive
    // across scenes. Leaving a lobby cannot safely turn those writes back on.
    private static volatile bool locked;
    internal static bool Locked => locked;

    internal static void Begin()
    {
        if (locked) return;
        locked = true;
        Coop.Log("Co-op: progression, stats, achievements and leaderboard updates are disabled until you restart the game.");
    }

    internal static void End()
    {
        if (!locked) return;
        if (Coop.ChoosingNow) Coop.Choosing(false);
        Coop.Log("Restart the game before playing solo to save progress again.");
    }

    [HarmonyTargetMethods]
    private static IEnumerable<MethodBase> Writes()
    {
        // Keep config, controller bindings and the normal shutdown handlers intact.
        yield return AccessTools.DeclaredMethod(typeof(SaveManager), nameof(SaveManager.SaveStats));
        yield return AccessTools.DeclaredMethod(typeof(SaveManager), nameof(SaveManager.SaveProgression));

        yield return AccessTools.DeclaredMethod(typeof(Leaderboards), nameof(Leaderboards.UploadScore));
        yield return AccessTools.DeclaredMethod(typeof(SteamLeaderboardsManagerNew), nameof(SteamLeaderboardsManagerNew.QueueLeaderboardUpload));
        yield return AccessTools.DeclaredMethod(typeof(SteamLeaderboardsManagerNew), nameof(SteamLeaderboardsManagerNew.CheckUploadQueue));
        yield return AccessTools.DeclaredMethod(typeof(SteamLeaderboardsManagerNew), nameof(SteamLeaderboardsManagerNew.UploadLeaderboardScore));

        yield return AccessTools.DeclaredMethod(typeof(MyAchievements), nameof(MyAchievements.SyncToSteamAchievements));
        yield return AccessTools.DeclaredMethod(typeof(SteamAchievementsManager), nameof(SteamAchievementsManager.TryUnlockAchievement));
        yield return AccessTools.DeclaredMethod(typeof(SteamAchievementsManager), nameof(SteamAchievementsManager.TryUploadAchievements));
        yield return AccessTools.DeclaredMethod(typeof(MyStats), nameof(MyStats.SynToSteamStats));
        yield return AccessTools.DeclaredMethod(typeof(SteamStatsManager), nameof(SteamStatsManager.OnStatUpdated));
        yield return AccessTools.DeclaredMethod(typeof(SteamStatsManager), nameof(SteamStatsManager.SetCachedStats));
        yield return AccessTools.DeclaredMethod(typeof(SteamStatsManager), nameof(SteamStatsManager.TryUploadStats));

        // Steam can flush its local cache on exit. Block the mutations themselves,
        // including both SetStat overloads, not just explicit uploads.
        foreach (var method in AccessTools.GetDeclaredMethods(typeof(SteamUserStats)))
        {
            if (method.Name is nameof(SteamUserStats.SetAchievement) or nameof(SteamUserStats.SetStat)
                or nameof(SteamUserStats.UpdateAvgRateStat) or nameof(SteamUserStats.StoreStats)
                or nameof(SteamUserStats.IndicateAchievementProgress)
                or nameof(SteamUserStats.UploadLeaderboardScore))
                yield return method;
        }
    }

    [HarmonyPrefix]
    private static bool AllowWrite() => !Locked;
}

[HarmonyPatch(typeof(SaveManager), nameof(SaveManager.SaveTemp))]
internal static class SavePathGuard
{
    // Also cover direct calls to the underlying writer (e.g. during shutdown).
    [HarmonyPrefix]
    private static bool AllowPath(SaveManager __instance, string __1)
    {
        if (!Isolation.Locked) return true;
        return !string.Equals(__1, __instance.GetStatsPath(), StringComparison.OrdinalIgnoreCase)
            && !string.Equals(__1, __instance.GetProgressionPath(), StringComparison.OrdinalIgnoreCase);
    }
}
