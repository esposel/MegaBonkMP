using Assets.Scripts.Inventory__Items__Pickups.Chests;
using Assets.Scripts.Inventory__Items__Pickups.GoldAndMoney;
using Assets.Scripts.Inventory__Items__Pickups.Interactables;
using Assets.Scripts.Inventory__Items__Pickups.Pickups;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MegaBonkMP;

[HarmonyPatch]
internal static class LootHooks
{
    const byte PickupSpawn = 20, ChestSpawn = 21, MoneySpawn = 22, ManifestEnd = 23;
    static readonly Dictionary<int, uint> chestIds = new();
    readonly record struct Chest(uint Id, Vector3 Position, EChest Type, float Yaw)
    {
        internal void Write(BinaryWriter writer)
        {
            WriteSpawn(writer, Id, Position);
            writer.Write((byte)Type);
            writer.Write(Yaw);
        }
    }
    static readonly List<Chest> manifest = new();
    static readonly Dictionary<EChest, GameObject> examples = new();
    static List<InteractableChest>? unassigned;
    static PersonalLoot ledger = new();
    static uint next;
    static uint pendingChest;
    static int deathRewardDepth, moneyDepth;
    static bool manifestComplete;

    internal static void Clear()
    {
        chestIds.Clear();
        manifest.Clear();
        examples.Clear();
        unassigned = null;
        next = pendingChest = 0;
        manifestComplete = false;
        ledger = new PersonalLoot();
        deathRewardDepth = moneyDepth = 0;
    }

    // A guest taking over the run republishes the chests it still has, with the
    // old host's ids, and numbers new drops far past anything already sent.
    internal static void TakeOver()
    {
        manifest.Clear();
        uint top = next;
        foreach (var chest in Object.FindObjectsOfType<InteractableChest>())
        {
            if (!chest || !chestIds.TryGetValue(chest.GetInstanceID(), out uint id)) continue;
            manifest.Add(new Chest(id, chest.transform.position, chest.chestType, chest.transform.eulerAngles.y));
            top = Math.Max(top, id);
        }
        unassigned = null;
        next = top + 1_000_000;
        manifestComplete = true;
    }

    static void WriteSpawn(BinaryWriter w, uint id, Vector3 p)
    {
        w.Write(id);
        w.Write(p.x); w.Write(p.y); w.Write(p.z);
    }

    internal static void Manifest()
    {
        var local = Object.FindObjectsOfType<InteractableChest>().ToList();
        foreach (var chest in local) examples[chest.chestType] = chest.gameObject;
        if (!Coop.IsHost) { unassigned = local; return; }
        foreach (var chest in local) Publish(chest);
        manifestComplete = true;
    }

    // Host-opened chests may already be destroyed. Replay the original IDs,
    // never old XP or gold drops, and only to the newly admitted player.
    internal static void SendManifest(ulong peer)
    {
        foreach (var chest in manifest) Coop.SendGuest(peer, ChestSpawn, chest.Write);
        Coop.SendGuest(peer, ManifestEnd, _ => { });
    }

    static void Publish(InteractableChest chest)
    {
        if (chestIds.ContainsKey(chest.GetInstanceID())) return;
        uint id = ++next;
        chestIds[chest.GetInstanceID()] = id;
        var entry = new Chest(id, chest.transform.position, chest.chestType, chest.transform.eulerAngles.y);
        manifest.Add(entry);
        if (manifestComplete) Coop.Broadcast(ChestSpawn, entry.Write);
    }

    [HarmonyPostfix, HarmonyPatch(typeof(InteractableChest), nameof(InteractableChest.Start))]
    static void Dynamic(InteractableChest __instance)
    {
        if (Coop.Active && manifestComplete && Coop.IsHost) Publish(__instance);
    }

    [HarmonyPrefix, HarmonyPatch(typeof(EffectManager), nameof(EffectManager.CheckChestSpawn))]
    static bool RollDrop() => !Coop.Active || Coop.IsHost;

    [HarmonyPrefix, HarmonyPatch(typeof(InteractableChest), nameof(InteractableChest.Interact))]
    static bool Open(InteractableChest __instance, out uint __state)
    {
        __state = 0;
        if (!Coop.Active) return true;
        if (!Coop.InStage || Coop.Dead || Coop.ChoosingNow || pendingChest != 0 ||
            !chestIds.TryGetValue(__instance.GetInstanceID(), out uint id) ||
            !ledger.Reserve(Coop.Self, id, __instance.CanAfford())) return false;
        __state = pendingChest = id;
        // Leave payment, discounts, luck, animation and the price curve to the
        // native Interact method. No other process executes this interaction.
        return true;
    }

    [HarmonyPostfix, HarmonyPatch(typeof(InteractableChest), nameof(InteractableChest.Interact))]
    static void Opened(uint __state, bool __result)
    {
        if (__state != 0 && !__result && __state == pendingChest) CancelPending();
    }

    // Interact brings up a confirmation screen before charging the player.
    // Only cancel while there is no roll yet; discarding a rolled item counts.
    [HarmonyPrefix, HarmonyPatch(typeof(ChestOpening), nameof(ChestOpening.OpenChest))]
    static void Rolled() => pendingChest = 0;

    [HarmonyPostfix, HarmonyPatch(typeof(ChestWindowUi), nameof(ChestWindowUi.OnClose))]
    static void CancelPending()
    {
        if (!Coop.Active || pendingChest == 0) return;
        ledger.Cancel(Coop.Self, pendingChest);
        pendingChest = 0;
    }

    // Only capture native enemy rewards, not pickups generated by a personal
    // weapon, pot or item. Remote Enemy.Kill still runs local death visuals.
    [HarmonyPrefix, HarmonyPatch(typeof(PickupManager), nameof(PickupManager.OnEnemyDied))]
    static bool BeginPickup(out bool __state) => BeginReward(out __state);

    [HarmonyPrefix, HarmonyPatch(typeof(MoneyUtility), nameof(MoneyUtility.OnEnemyDied))]
    static bool BeginGold(out bool __state) => BeginReward(out __state);

    static bool BeginReward(out bool captured)
    {
        captured = Coop.Active && Coop.IsHost;
        if (captured) deathRewardDepth++;
        return !Coop.Active || captured;
    }

    [HarmonyPostfix, HarmonyPatch(typeof(PickupManager), nameof(PickupManager.OnEnemyDied))]
    static void EndPickup(bool __state) { if (__state) deathRewardDepth--; }

    [HarmonyPostfix, HarmonyPatch(typeof(MoneyUtility), nameof(MoneyUtility.OnEnemyDied))]
    static void EndGold(bool __state) { if (__state) deathRewardDepth--; }

    [HarmonyPrefix, HarmonyPatch(typeof(MoneyUtility), nameof(MoneyUtility.SpawnMoney))]
    static void Money(int __0, Vector3 __1, out bool __state)
    {
        __state = deathRewardDepth > 0 && __0 > 0;
        if (!__state) return;
        moneyDepth++;
        Coop.Broadcast(MoneySpawn, w => { WriteSpawn(w, ++next, __1); w.Write(__0); });
    }

    [HarmonyPostfix, HarmonyPatch(typeof(MoneyUtility), nameof(MoneyUtility.SpawnMoney))]
    static void MoneyDone(bool __state) { if (__state) moneyDepth--; }

    [HarmonyPrefix, HarmonyPatch(typeof(PickupManager), nameof(PickupManager.SpawnPickup))]
    static void Pickup(EPickup __0, Vector3 __1, int __2, bool __3, float __4)
    {
        if (deathRewardDepth <= 0 || moneyDepth > 0) return;
        Coop.Broadcast(PickupSpawn, w =>
        {
            WriteSpawn(w, ++next, __1);
            w.Write((byte)__0); w.Write(__2); w.Write(__3); w.Write(__4);
        });
    }

    internal static void Receive(ulong peer, byte kind, BinaryReader r)
    {
        if (Coop.IsHost || peer != Coop.Host) return;
        if (kind == ManifestEnd)
        {
            if (unassigned != null)
                foreach (var extra in unassigned) if (extra) extra.gameObject.SetActive(false);
            unassigned = null;
            manifestComplete = true;
            return;
        }
        uint id = r.ReadUInt32();
        var p = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
        if (!(p.sqrMagnitude < 1e10f) || !ledger.Receive(Coop.Self, id)) return;
        switch (kind)
        {
            case ChestSpawn:
                PlaceChest(id, p, (EChest)r.ReadByte(), r.ReadSingle());
                break;
            case MoneySpawn:
                int amount = r.ReadInt32();
                if (amount > 0) MoneyUtility.SpawnMoney(amount, p);
                break;
            case PickupSpawn:
                var type = (EPickup)r.ReadByte();
                int value = r.ReadInt32();
                bool offset = r.ReadBoolean();
                float delay = r.ReadSingle();
                // Gold uses MoneyFlying.Set; the generic pickup pool has no
                // valid Gold prefab in build 21750826.
                if (type == EPickup.Gold && value > 0) MoneyUtility.SpawnMoney(value, p);
                else if (type != EPickup.Gold && (int)type <= (int)EPickup.Silver && float.IsFinite(delay))
                    PickupManager.Instance.SpawnPickup(type, p, value, offset, delay);
                break;
        }
    }

    static void PlaceChest(uint id, Vector3 pos, EChest type, float yaw)
    {
        if (!float.IsFinite(yaw) || (int)type > (int)EChest.Ghost) throw new InvalidDataException();
        var chest = unassigned?.Where(c => c && c.chestType == type)
            .OrderBy(c => (c.transform.position - pos).sqrMagnitude).FirstOrDefault();
        if (chest) unassigned!.Remove(chest!);
        else
        {
            var spawner = Object.FindObjectOfType<SpawnInteractables>();
            examples.TryGetValue(type, out var prefab);
            if (spawner && type is EChest.Normal or EChest.Free)
                prefab = type == EChest.Free ? spawner.chestFree : spawner.chest;
            if (!prefab && spawner) prefab = spawner.chest;
            if (!prefab) throw new InvalidDataException($"Chest type {type} not found.");
            var obj = Object.Instantiate(prefab!, pos, Quaternion.Euler(0, yaw, 0));
            chest = obj.GetComponentInChildren<InteractableChest>(true);
            if (!chest) throw new InvalidDataException("Missing chest component on prefab.");
            chest.chestType = type;
            obj.SetActive(true);
        }
        chest!.transform.position = pos;
        chest.transform.rotation = Quaternion.Euler(0, yaw, 0);
        chestIds[chest.GetInstanceID()] = id;
    }
}
