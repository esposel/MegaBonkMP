using System.Reflection;
using Actors.Enemies;
using Assets.Scripts.Actors;
using Assets.Scripts.Actors.Enemies;
using Assets.Scripts.Game.Combat;
using Assets.Scripts.Game.Combat.EnemySpecialAttacks;
using Assets.Scripts.Game.Spawning.New;
using Assets.Scripts.Managers;
using HarmonyLib;
using UnityEngine;

namespace MegaBonkMP;

internal static partial class Enemies
{
    const int HitBatch = 32, Burst = 256;
    const float HitsPerSecond = 512, MaxRange = 180, MaxDamage = 10_000_000;
    readonly record struct Hit(uint Id, float Amount, Vector3 Direction, float Knockback, bool Crit, EElement Element);
    sealed class Budget
    {
        internal uint Sequence;
        internal float Time, Remaining = Burst;
    }

    static readonly List<Hit> hits = new(Burst);
    static readonly Dictionary<ulong, Budget> budgets = new();
    static uint hitSequence;

    static void ClearCombat()
    {
        hitSequence = 0;
        hits.Clear();
        budgets.Clear();
    }

    [HarmonyPrefix, HarmonyPatch(typeof(Enemy), nameof(Enemy.DamageFromPlayerWeapon))]
    static bool Weapon(Enemy __instance, DamageContainer __0) => Forward(__instance, __0);

    [HarmonyPrefix, HarmonyPatch(typeof(Enemy), nameof(Enemy.DamageFromPlayerOther))]
    static bool Other(Enemy __instance, DamageContainer __0) => Forward(__instance, __0);

    static bool Forward(Enemy enemy, DamageContainer dc)
    {
        if (!Coop.Active) return true;
        if (!Client) return Coop.CanAttack(Coop.Self);
        // Intercept only the two player entry points, never a nested Damage or
        // world effects. DamageContainer is pooled: copy values before returning.
        if (!Coop.ChoosingNow && !Coop.Dead && dc != null && hits.Count < Burst &&
            byLocalId.TryGetValue(enemy.id, out var r) && !r.Data.Invulnerable && dc.damage > 0)
        {
            hits.Add(new Hit(r.Goal.Id, dc.damage, dc.direction.normalized,
                Mathf.Clamp(dc.knockback, 0, 100), dc.crit, dc.element));
        }
        return false;
    }

    static void FlushHits()
    {
        if (Coop.Dead || Coop.ChoosingNow) hits.Clear();
        for (int i = 0; i < hits.Count; i += HitBatch)
        {
            uint seq = ++hitSequence;
            int count = Math.Min(HitBatch, hits.Count - i);
            Coop.SendHost(Hits, w =>
            {
                w.Write(seq);
                w.Write((byte)count);
                for (int j = i; j < i + count; j++)
                {
                    var hit = hits[j];
                    w.Write(hit.Id);
                    w.Write(hit.Amount);
                    w.Write(hit.Direction.x);
                    w.Write(hit.Direction.y);
                    w.Write(hit.Direction.z);
                    w.Write(hit.Knockback);
                    w.Write(hit.Crit);
                    w.Write((byte)hit.Element);
                }
            });
        }
        hits.Clear();
    }

    static void ReceiveHits(ulong peer, BinaryReader reader)
    {
        if (!Coop.CanAttack(peer) || !Coop.Avatars.TryGetValue(peer, out var avatar) || !avatar) return;
        var stream = reader.BaseStream;
        if (stream.Length - stream.Position < 5) return;
        uint seq = reader.ReadUInt32();
        int count = reader.ReadByte();
        if (count is 0 or > HitBatch || stream.Length - stream.Position != count * 26) return;
        if (!budgets.TryGetValue(peer, out var budget)) budgets.Add(peer, budget = new Budget());
        if (unchecked((int)(seq - budget.Sequence)) <= 0) return;
        budget.Sequence = seq;
        float now = Time.unscaledTime;
        budget.Remaining = Math.Min(Burst, budget.Remaining + (now - budget.Time) * HitsPerSecond);
        budget.Time = now;
        if (budget.Remaining < count) return;
        budget.Remaining -= count;
        var origin = avatar.position;
        for (int i = 0; i < count; i++)
        {
            uint id = reader.ReadUInt32();
            float amount = reader.ReadSingle();
            var direction = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
            float knockback = reader.ReadSingle();
            bool crit = reader.ReadBoolean();
            byte element = reader.ReadByte();
            if (!(amount > 0 && amount <= MaxDamage) || !(knockback >= 0 && knockback <= 100) ||
                !(direction.sqrMagnitude <= 1.01f) || element > (byte)EElement.Bleed ||
                !sources.TryGetValue(id, out var source) || !source.Sent.HasValue) continue;
            var enemy = source.Unit;
            if (!enemy || enemy.id != id || enemy.isInvulnerable || enemy.IsDeadOrDyingNextFrame() ||
                !enemy.CanTakeDamage() || !((enemy.transform.position - origin).sqrMagnitude <= MaxRange * MaxRange)) continue;

            // No remote execute, armor bypass, damage source, proc chain or kill
            // command. Don't run the host's weapon/loadout modifiers a second time.
            var dc = new DamageContainer(0f, "Coop")
            {
                enemy = enemy, damage = Math.Min(amount, Math.Max(1, enemy.maxHp)),
                direction = direction.normalized, knockback = knockback, crit = crit,
                element = (EElement)element, flags = DcFlags.None, canProcJoe = false
            };
            enemy.DamageExternal(dc);
        }
    }

    // Host only: the living enemy closest to a point, for the local bot's weapon.
    internal static Enemy? Nearest(Vector3 point, float range)
    {
        if (!Coop.Active || !Coop.IsHost) return null;
        Enemy? best = null;
        float distance = range * range;
        foreach (var source in sources.Values)
        {
            var e = source.Unit;
            if (!e || e.isInvulnerable || e.IsDeadOrDyingNextFrame()) continue;
            float d = (e.transform.position - point).sqrMagnitude;
            if (d >= distance) continue;
            best = e;
            distance = d;
        }
        return best;
    }

    // Host only: wire ids of enemies the local bot's projectile touches. The bot
    // reports them in a Hits packet, the same way a guest's game reports its hits.
    internal static void BotScan(Vector3 point, float radius, HashSet<uint> hit, List<uint> output)
    {
        if (!Coop.Active || !Coop.IsHost) return;
        float limit = radius * radius;
        foreach (var pair in sources)
        {
            var e = pair.Value.Unit;
            if (!e || hit.Contains(pair.Key) || e.isInvulnerable || e.IsDeadOrDyingNextFrame()) continue;
            var d = e.transform.position + Vector3.up * .8f - point;
            d.y *= .5f;
            if (d.sqrMagnitude > limit) continue;
            hit.Add(pair.Key);
            output.Add(pair.Key);
        }
    }

    internal const byte HitsKind = Hits, MaxHitsPerPacket = HitBatch;

    // The exact layout FlushHits sends and ReceiveHits reads.
    internal static void WriteHits(BinaryWriter w, uint seq,
        IReadOnlyList<(uint Id, float Amount, Vector3 Direction, float Knockback, bool Crit, byte Element)> list, int start, int count)
    {
        w.Write(seq);
        w.Write((byte)count);
        for (int j = start; j < start + count; j++)
        {
            var hit = list[j];
            w.Write(hit.Id);
            w.Write(hit.Amount);
            w.Write(hit.Direction.x);
            w.Write(hit.Direction.y);
            w.Write(hit.Direction.z);
            w.Write(hit.Knockback);
            w.Write(hit.Crit);
            w.Write(hit.Element);
        }
    }

    // Synchronize the actual attack chosen by the host. Each game's native
    // prefab handles telegraphs, projectiles and damage against its own player.
    [HarmonyPostfix, HarmonyPatch(typeof(SpecialAttackController), nameof(SpecialAttackController.UseSpecialAttack))]
    static void StartedAttack(SpecialAttackController __instance, EnemySpecialAttack __0)
    {
        if (!Coop.Active || !Coop.IsHost || __0 == null) return;
        var enemy = __instance.enemy;
        if (!enemy || !sources.TryGetValue(enemy.id, out var source)) return;
        var attacks = enemy.enemyData.specialAttacks;
        if (attacks == null) return;
        for (int i = 0; i < attacks.Length; i++)
        {
            var attack = attacks[i];
            if (attack == null || (attack.Pointer != __0.Pointer &&
                (attack.attackPrefab != __0.attackPrefab || attack.attackName != __0.attackName))) continue;
            if (source.Sent == null)
            {
                var data = Describe(source);
                source.Sent = data;
                source.Refresh = Time.unscaledTime + 5;
                spawns.Add((ReadPose(enemy), data));
                FlushSpawns();
            }
            SendSpecial(enemy.id, i, source.Target == 0 ? Coop.Self : source.Target);
            break;
        }
    }

    [HarmonyPostfix, HarmonyPatch(typeof(SpecialAttackController), nameof(SpecialAttackController.FinishAttack))]
    static void FinishedAttack(SpecialAttackController __instance)
    {
        if (Coop.Active && Coop.IsHost && __instance.enemy) SendSpecial(__instance.enemy.id, -1);
    }

    static void SendSpecial(uint id, int index, ulong target = 0) => Coop.Broadcast(Special, w =>
    {
        w.Write(id);
        w.Write(index);
        w.Write(target);
    });

    static void ReceiveSpecial(BinaryReader reader)
    {
        uint id = reader.ReadUInt32();
        int index = reader.ReadInt32();
        ulong target = reader.ReadUInt64();
        if (!replicas.TryGetValue(id, out var r)) return;
        r.PendingAttack = index;
        r.AttackTarget = target;
        if (r.Unit) ReplayAttack(r, r.Unit!);
    }

    static void ReplayAttack(Replica r, Enemy enemy)
    {
        if (r.PendingAttack is not int index) return;
        r.PendingAttack = null;
        var controller = enemy.specialAttackController;
        if (controller == null) return;
        if (controller.isAttacking) controller.FinishAttack();
        var attacks = enemy.enemyData.specialAttacks;
        if (index < 0 || attacks == null || index >= attacks.Length || attacks[index] == null) return;
        if (r.AttackTarget == Coop.Self && PlayerMovement.Instance)
            enemy.FollowTarget(PlayerMovement.Instance.transform);
        else if (Coop.Avatars.TryGetValue(r.AttackTarget, out var target) && target)
            enemy.FollowTarget(target);
        controller.UseSpecialAttack(attacks[index]);
    }

    [HarmonyPatch]
    static class SpawnGuard
    {
        [HarmonyTargetMethods]
        static IEnumerable<MethodBase> Methods() => AccessTools.GetDeclaredMethods(typeof(EnemyManager))
            .Where(m => m.Name is nameof(EnemyManager.SpawnEnemy) or nameof(EnemyManager.SpawnBoss));

        [HarmonyPrefix]
        static bool Allow() => !Client || spawning;
    }

    [HarmonyPatch]
    static class SimulationGuard
    {
        [HarmonyTargetMethods]
        static IEnumerable<MethodBase> Methods()
        {
            // Keep native EnemyManager/Enemy updates, pool lifecycle, renderer,
            // player contact damage and the game's health checks running.
            yield return AccessTools.DeclaredMethod(typeof(BaseSummoner), nameof(BaseSummoner.Tick));
            yield return AccessTools.DeclaredMethod(typeof(SummonerController), nameof(SummonerController.EventMiniboss));
            yield return AccessTools.DeclaredMethod(typeof(SpecialAttackController), nameof(SpecialAttackController.Tick));
            yield return AccessTools.DeclaredMethod(typeof(EnemyMovementRb), nameof(EnemyMovementRb.MyFixedUpdate));
            // MyUpdate shares a native stub with unrelated IL2CPP methods.
            // Movement is driven by MyFixedUpdate on this build.
            yield return AccessTools.DeclaredMethod(typeof(EnemyBehaviour), nameof(EnemyBehaviour.FixedUpdate));
            yield return AccessTools.DeclaredMethod(typeof(Enemy), nameof(Enemy.TryDespawn));
            yield return AccessTools.DeclaredMethod(typeof(Enemy), nameof(Enemy.TryTeleport));
            yield return AccessTools.DeclaredMethod(typeof(Enemy), nameof(Enemy.VerifyPosition));
            yield return AccessTools.DeclaredMethod(typeof(Enemy), nameof(Enemy.AddDebuff));
        }

        [HarmonyPrefix]
        static bool Allow() => !Client;
    }

    [HarmonyPatch]
    static class ReplicaGuard
    {
        [HarmonyTargetMethods]
        static IEnumerable<MethodBase> Methods()
        {
            yield return AccessTools.DeclaredMethod(typeof(Enemy), nameof(Enemy.DamageExternal));
            yield return AccessTools.DeclaredMethod(typeof(Enemy), nameof(Enemy.Damage));
            yield return AccessTools.DeclaredMethod(typeof(Enemy), nameof(Enemy.Heal));
            yield return AccessTools.DeclaredMethod(typeof(Enemy), nameof(Enemy.Kill));
        }

        [HarmonyPrefix]
        static bool Allow(Enemy __instance) => !Client || !byLocalId.ContainsKey(__instance.id);
    }
}
