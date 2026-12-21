using System.Reflection;
using Assets.Scripts.Inventory__Items__Pickups;
using Assets.Scripts.Inventory__Items__Pickups.AbilitiesActives;
using Assets.Scripts.Inventory__Items__Pickups.Weapons;
using Assets.Scripts.UI.InGame.Levelup;
using Assets.Scripts.Utility;
using HarmonyLib;
using UnityEngine;

namespace MegaBonkMP;

[HarmonyPatch]
internal static class ChoiceHooks
{
    internal static bool Choosing => Coop.Active && Coop.ChoosingNow;

    internal static void RestoreCursor()
    {
        if (!Choosing) WindowManager.RefreshCursor();
    }

    private static void SetChoosing(bool active)
    {
        if (!Coop.Active || Coop.Dead || Coop.ChoosingNow == active) return;
        Coop.Choosing(active);
        if (active)
        {
            if (MyTime.paused) MyTime.Unpause();
            UnlockCursor();
        }
        else
        {
            WindowManager.RefreshCursor();
        }
    }

    // Cover the opening frame, before the controller's LateUpdate. Never replace
    // Open/OnClose: the game still owns the buttons, focus and reward queue.
    [HarmonyPrefix, HarmonyPatch(typeof(ChestWindowUi), nameof(ChestWindowUi.Open))]
    private static void ChestOpening() => SetChoosing(true);

    [HarmonyPrefix, HarmonyPatch(typeof(LevelupScreen), nameof(LevelupScreen.Open))]
    private static void LevelOpening() => SetChoosing(true);

    [HarmonyPrefix, HarmonyPatch(typeof(LevelupScreen), nameof(LevelupScreen.ShowLevelupScreen))]
    private static void LevelShowing() => SetChoosing(true);

    [HarmonyPostfix, HarmonyPatch(typeof(ChestWindowUi), nameof(ChestWindowUi.OnClose))]
    private static void ChestClosed() => SetChoosing(false);

    [HarmonyPostfix, HarmonyPatch(typeof(LevelupScreen), nameof(LevelupScreen.OnClose))]
    private static void LevelClosed() => SetChoosing(false);

    [HarmonyPostfix, HarmonyPatch(typeof(LevelupScreen), nameof(LevelupScreen.CloseLevelupScreen))]
    private static void LevelHidden() => SetChoosing(false);

    [HarmonyPostfix, HarmonyPatch(typeof(EncounterWindows), nameof(EncounterWindows.RewardFinished))]
    private static void RewardFinished(EncounterWindows __instance) => Sync(__instance);

    [HarmonyPostfix, HarmonyPatch(typeof(EncounterWindows), nameof(EncounterWindows.LateUpdate))]
    private static void Sync(EncounterWindows __instance)
    {
        if (!Coop.Active) return;
        // A queued reward is not an open window. Reconcile the live controller
        // also when a native call bypasses an Open/OnClose detour.
        var window = __instance.activeEncounterWindow;
        SetChoosing(LevelupScreen.isLevelingUp || (__instance.encounterInProgress && window != null &&
            (window == __instance.chestWindow || window == __instance.levelupScreen)));
    }

    [HarmonyPrefix, HarmonyPatch(typeof(EncounterWindows), nameof(EncounterWindows.OnDestroy))]
    private static void WindowsDestroyed()
    {
        if (Choosing) Coop.Choosing(false);
    }

    [HarmonyPrefix, HarmonyPatch(typeof(MyTime), nameof(MyTime.Pause))]
    private static bool AllowPause() => !Coop.Active;

    [HarmonyPrefix, HarmonyPatch(typeof(MyTime), nameof(MyTime.SetTimeScale))]
    // No reward-screen freeze in co-op, and no death slow motion once this
    // player is down: the host's world is everyone's world.
    private static bool AllowScale(float __0) =>
        (!Choosing || __0 > 0f) && !(Coop.Active && Coop.InStage && Coop.Dead && !Coop.Ending && __0 < .99f);

    [HarmonyPostfix, HarmonyPatch(typeof(WindowManager), nameof(WindowManager.RefreshCursor))]
    private static void UnlockCursor()
    {
        if (!Choosing) return;
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
    }

    // PlayerInput is gameplay only. The window still receives MyInputManager input.
    [HarmonyPrefix, HarmonyPatch(typeof(PlayerInput), nameof(PlayerInput.CanInput))]
    private static bool AllowPlayerInput(ref bool __result)
    {
        if (!Choosing && !LobbyPanel.HostMenu && !(Coop.InStage && Coop.Dead && !Coop.Ending)) return true;
        __result = false;
        return false;
    }
}

[HarmonyPatch]
internal static class ChoiceAttackGuard
{
    [HarmonyTargetMethods]
    private static IEnumerable<MethodBase> AttackStarts()
    {
        yield return AccessTools.DeclaredMethod(typeof(WeaponInventory), nameof(WeaponInventory.Tick));
        yield return AccessTools.DeclaredMethod(typeof(WeaponBase), nameof(WeaponBase.Use));
        yield return AccessTools.DeclaredMethod(typeof(WeaponUtility), nameof(WeaponUtility.WeaponAttack));
        yield return AccessTools.DeclaredMethod(typeof(ActiveAbility), nameof(ActiveAbility.Use));
        yield return AccessTools.DeclaredMethod(typeof(CombatAura), nameof(CombatAura.FixedUpdate));
        yield return AccessTools.DeclaredMethod(typeof(ChunkersAttack), nameof(ChunkersAttack.StartAttack));
        yield return AccessTools.DeclaredMethod(typeof(LaserBeamAttack), nameof(LaserBeamAttack.StartLaser));
    }

    [HarmonyPrefix]
    private static bool AllowAttack() => !Coop.Dead && !ChoiceHooks.Choosing && !LobbyPanel.HostMenu;
}

[HarmonyPatch]
internal static class ProtectedHealth
{
    [HarmonyTargetMethods]
    private static IEnumerable<MethodBase> DamageSources()
    {
        yield return AccessTools.DeclaredMethod(typeof(PlayerHealth), nameof(PlayerHealth.DamagePlayer));
        yield return AccessTools.DeclaredMethod(typeof(PlayerHealth), nameof(PlayerHealth.DamagePlayerExternal));
        yield return AccessTools.DeclaredMethod(typeof(PlayerHealth), nameof(PlayerHealth.Damage));
    }

    [HarmonyPrefix]
    private static bool AllowDamage() => !Coop.Protected;
}
