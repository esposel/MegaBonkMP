using Actors.Enemies;
using Assets.Scripts.Actors;
using Assets.Scripts.Actors.Enemies;
using Assets.Scripts.Game.Combat;
using Assets.Scripts.Game.Combat.EnemyDebuffs;
using Assets.Scripts.Managers;
using HarmonyLib;
using UnityEngine;

namespace MegaBonkMP;

[HarmonyPatch]
internal static partial class Enemies
{
    const byte Spawn = 40, Move = 41, Remove = 42, Hits = 43, Special = 44;
    const int SpawnBatch = 16, MoveBatch = 42, RemoveBatch = 128;
    const float Interval = .1f;
    static bool Client => Coop.Active && !Coop.IsHost;
    static bool spawning;
    static uint sequence;
    static float nextFrame, nextScan, nextTarget;

    // Wire ids belong to EnemyManager on the host. The pool and local ids on
    // the other machines are independent, so never look up a wire id locally.
    sealed class Source
    {
        internal Enemy Unit = null!;
        internal float Size = 1, Refresh;
        internal int? BossSummoner;
        internal Transform? Following;
        internal ulong Target;
        internal Description? Sent;
    }

    readonly record struct Description(EEnemy Type, EEnemyFlag Flags, bool Boss, int Wave,
        float Size, float MaxHp, float Armor, int Shield, int MaxShield, bool Invulnerable);
    readonly record struct Pose(uint Id, Vector3 Position, byte Yaw, float Hp);
    sealed class Replica
    {
        internal Description Data;
        internal Pose Goal;
        internal uint Sequence;
        internal Enemy? Unit;
        internal Rigidbody? Body;
        internal bool WasKinematic;
        internal int? PendingAttack;
        internal ulong AttackTarget;
        internal Vector3 From;
        internal Quaternion Rotation, FromRotation;
        internal float Arrived, Retry;
    }

    static readonly Dictionary<uint, Source> sources = new();
    static readonly Dictionary<uint, Replica> replicas = new(), byLocalId = new();
    static readonly List<(Pose Pose, Description Data)> spawns = new(SpawnBatch);
    static readonly List<Pose> moves = new(MoveBatch);
    static readonly List<(uint Id, bool Died)> removals = new();

    internal static void Clear()
    {
        foreach (var replica in replicas.Values) RestoreBody(replica);
        replicas.Clear();
        byLocalId.Clear();
        sources.Clear();
        spawns.Clear();
        moves.Clear();
        removals.Clear();
        ClearCombat();
        sequence = 0;
        nextFrame = nextScan = nextTarget = 0;
        spawning = false;
    }

    // Include full descriptions on the next network frame after a late join.
    internal static void RefreshSpawns()
    {
        foreach (var source in sources.Values) source.Refresh = 0;
        nextFrame = nextScan = 0;
    }

    internal static void Tick()
    {
        if (!Coop.Active) return;
        var manager = EnemyManager.Instance;
        if (!manager || manager.enemies == null) return;
        float now = Time.unscaledTime;
        if (!Coop.IsHost)
        {
            foreach (var r in replicas.Values)
            {
                if (!r.Unit && now >= r.Retry) Materialize(manager, r, now);
                if (!r.Body) continue;
                float t = Mathf.Clamp01((now - r.Arrived) / Interval);
                r.Body!.position = Vector3.Lerp(r.From, r.Goal.Position, t);
                r.Body.rotation = Quaternion.Slerp(r.FromRotation, r.Rotation, t);
            }
            FlushHits();
            return;
        }
        FlushRemovals();
        if (now < nextFrame) return;
        nextFrame = now + Interval;
        sequence++;
        // Reconcile pool changes even if an IL2CPP call was inlined.
        bool scan = now >= nextScan;
        if (scan)
        {
            nextScan = now + 2;
            foreach (var pair in manager.enemies)
                if (!sources.ContainsKey(pair.Key) && pair.Value && !pair.Value.IsDeadOrDyingNextFrame())
                {
                    sources.Add(pair.Key, new Source { Unit = pair.Value });
                    LearnLayers(pair.Value);
                }
        }

        bool retarget = now >= nextTarget;
        if (retarget) nextTarget = now + .4f;
        foreach (var pair in sources)
        {
            var source = pair.Value;
            var e = source.Unit;
            if (!e || e.id != pair.Key || (scan && !manager.enemies.ContainsKey(pair.Key)))
            {
                EndSource(pair.Key, false);
                continue;
            }
            if (e.IsDeadOrDyingNextFrame())
            {
                EndSource(pair.Key, true);
                continue;
            }
            if (retarget) SelectTarget(source);
            var pose = ReadPose(e);
            var data = Describe(source);
            if (data != source.Sent || now >= source.Refresh)
            {
                source.Sent = data;
                source.Refresh = now + 5;
                spawns.Add((pose, data));
                if (spawns.Count == SpawnBatch) FlushSpawns();
            }
            else
            {
                moves.Add(pose);
                if (moves.Count == MoveBatch) FlushMoves();
            }
        }
        FlushSpawns();
        FlushMoves();
    }

    static void SelectTarget(Source source)
    {
        var e = source.Unit;
        if (e.state is not (EEnemyState.Default or EEnemyState.FollowTarget) || e.HasDebuff(EDebuff.Charm)) return;
        var player = PlayerMovement.Instance;
        if (!player) return;
        var local = player.transform;
        if (e.followTarget && e.followTarget != local && e.followTarget != source.Following) return;
        var pos = e.transform.position;
        Transform? best = Coop.Targetable(Coop.Self) ? local : null;
        ulong target = Coop.Self;
        float distance = best ? (local.position - pos).sqrMagnitude : float.PositiveInfinity;
        foreach (var pair in Coop.Avatars)
        {
            if (!pair.Value || !Coop.Targetable(pair.Key)) continue;
            float d = (pair.Value.position - pos).sqrMagnitude;
            if (d >= distance) continue;
            best = pair.Value;
            target = pair.Key;
            distance = d;
        }
        source.Target = target;
        // A destroyed target compares equal to null but is still referenced.
        var current = e.followTarget;
        bool stale = (object?)current != null && !current;
        if (!best || (!stale && (best == e.followTarget || (best == local && source.Following is null)))) return;
        e.FollowTarget(best!);
        source.Following = best;
    }

    // Turn mirrored enemies into ordinary local ones: physics and AI back on,
    // health matched to the host's last report, chasing this player. Used when
    // this guest takes over the run or continues it solo.
    internal static void Adopt()
    {
        var player = PlayerMovement.Instance;
        foreach (var r in replicas.Values)
        {
            var e = r.Unit;
            if (e) byLocalId.Remove(e!.id);
            RestoreBody(r);
            if (!e || e!.IsDeadOrDyingNextFrame()) continue;
            try
            {
                float excess = e.hp - r.Goal.Hp;
                if (r.Goal.Hp > 0 && excess > 0)
                    e.DamageExternal(new DamageContainer(0f, "Coop")
                    {
                        enemy = e, damage = excess, flags = DcFlags.None, canProcJoe = false
                    });
                if (player && !e.IsDeadOrDyingNextFrame()) e.FollowTarget(player.transform);
            }
            catch (Exception ex) { Coop.Log("Enemy adopt: " + ex.Message); }
        }
        replicas.Clear();
        byLocalId.Clear();
        nextScan = nextFrame = 0;
    }

    // A new host numbers its enemies independently. Let the old mirrors fade
    // out; the new host's first frames bring every enemy back.
    internal static void DropReplicas()
    {
        foreach (uint id in replicas.Keys.ToList()) Retire(id, false);
        replicas.Clear();
        byLocalId.Clear();
    }

    // Before a teammate's marker is destroyed, enemies chasing it go back to the
    // local player. Works even after co-op has stopped ticking.
    internal static void Release(Transform avatar)
    {
        var manager = EnemyManager.Instance;
        var player = PlayerMovement.Instance;
        if (!manager || manager.enemies == null || !player) return;
        foreach (var pair in manager.enemies)
        {
            var e = pair.Value;
            if (!e) continue;
            // Also catch anything left chasing a marker that is already gone.
            var current = e.followTarget;
            bool stale = (object?)current != null && !current;
            if (!stale && (current == null || current.Pointer != avatar.Pointer)) continue;
            try { e.FollowTarget(player.transform); }
            catch (Exception ex) { Coop.Log("Enemy retarget: " + ex.Message); }
            if (sources.TryGetValue(pair.Key, out var source)) source.Following = null;
        }
    }

    // Physics layers enemies live on, so the local bot doesn't treat them as walls.
    static readonly HashSet<int> enemyLayers = new();
    internal static IReadOnlyCollection<int> Layers => enemyLayers;

    static void LearnLayers(Enemy e)
    {
        if (enemyLayers.Count >= 4) return;
        enemyLayers.Add(e.gameObject.layer);
        var collider = e.GetComponentInChildren<Collider>();
        if (collider) enemyLayers.Add(collider.gameObject.layer);
    }

    // Host only: enemies within radius of a point, for the local bot's contact damage.
    internal static int CountNear(Vector3 point, float radius)
    {
        if (!Coop.Active || !Coop.IsHost) return 0;
        int count = 0;
        float limit = radius * radius;
        foreach (var source in sources.Values)
        {
            var e = source.Unit;
            if (!e || e.IsDeadOrDyingNextFrame()) continue;
            var d = e.transform.position - point;
            d.y *= .5f;
            if (d.sqrMagnitude <= limit) count++;
        }
        return count;
    }

    static Description Describe(Source source)
    {
        var e = source.Unit;
        return new(e.enemyData.enemyName, e.enemyFlag, source.BossSummoner.HasValue, source.BossSummoner ?? e.waveNumber, source.Size,
            e.maxHp, e.armor, e.armorCurrent, e.armorMax, e.isInvulnerable);
    }

    static Pose ReadPose(Enemy e)
    {
        var tr = e.transform;
        return new(e.id, tr.position, (byte)(tr.eulerAngles.y * (255f / 360f)), e.hp);
    }

    static void WritePose(BinaryWriter w, Pose pose)
    {
        w.Write(pose.Id);
        w.Write(pose.Position.x);
        w.Write(pose.Position.y);
        w.Write(pose.Position.z);
        w.Write(pose.Yaw);
        w.Write(pose.Hp);
    }

    static void FlushSpawns()
    {
        if (spawns.Count == 0) return;
        Coop.Broadcast(Spawn, w =>
        {
            w.Write(sequence);
            w.Write((byte)spawns.Count);
            foreach (var (pose, data) in spawns)
            {
                WritePose(w, pose);
                w.Write((byte)data.Type);
                w.Write((byte)data.Flags);
                w.Write(data.Boss);
                w.Write(data.Wave);
                w.Write(data.Size);
                w.Write(data.MaxHp);
                w.Write(data.Armor);
                w.Write(data.Shield);
                w.Write(data.MaxShield);
                w.Write(data.Invulnerable);
            }
        });
        spawns.Clear();
    }

    static void FlushMoves()
    {
        if (moves.Count == 0) return;
        Coop.Broadcast(Move, w =>
        {
            w.Write(sequence);
            w.Write((byte)moves.Count);
            foreach (var pose in moves) WritePose(w, pose);
        }, false);
        moves.Clear();
    }

    static void FlushRemovals()
    {
        for (int i = 0; i < removals.Count; i += RemoveBatch)
        {
            int count = Math.Min(RemoveBatch, removals.Count - i);
            Coop.Broadcast(Remove, w =>
            {
                w.Write((byte)count);
                for (int j = i; j < i + count; j++)
                {
                    w.Write(removals[j].Id);
                    w.Write(removals[j].Died);
                }
            });
        }
        removals.Clear();
    }

    internal static void Receive(ulong peer, byte kind, BinaryReader reader)
    {
        if (!Coop.Active || peer == Coop.Self) return;
        if (Coop.IsHost)
        {
            if (kind == Hits) ReceiveHits(peer, reader);
            return;
        }
        if (peer != Coop.Host) return;
        switch (kind)
        {
            case Spawn:
            case Move:
                uint seq = reader.ReadUInt32();
                int count = reader.ReadByte();
                if (count > (kind == Spawn ? SpawnBatch : MoveBatch)) return;
                for (int i = 0; i < count; i++) ReadReplica(reader, seq, kind == Spawn);
                break;
            case Remove:
                int n = reader.ReadByte();
                if (n > RemoveBatch) return;
                for (int i = 0; i < n; i++) Retire(reader.ReadUInt32(), reader.ReadBoolean());
                break;
            case Special:
                ReceiveSpecial(reader);
                break;
        }
    }

    static void ReadReplica(BinaryReader reader, uint seq, bool full)
    {
        uint id = reader.ReadUInt32();
        var position = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        var pose = new Pose(id, position, reader.ReadByte(), reader.ReadSingle());
        bool known = replicas.TryGetValue(id, out var r);
        if (full)
        {
            var data = new Description((EEnemy)reader.ReadByte(), (EEnemyFlag)reader.ReadByte(),
                reader.ReadBoolean(), reader.ReadInt32(), reader.ReadSingle(), reader.ReadSingle(),
                reader.ReadSingle(), reader.ReadInt32(), reader.ReadInt32(), reader.ReadBoolean());
            if (r == null) replicas.Add(id, r = new Replica());
            // A reliable description can arrive after a newer unreliable pose.
            r.Data = data;
            if (r.Unit) ApplyStatus(r.Unit!, data);
        }
        if (r == null || (known && unchecked((int)(seq - r.Sequence)) <= 0)) return;
        r.Sequence = seq;
        bool changed = r.Goal.Hp != pose.Hp;
        r.Goal = pose;
        r.Rotation = Quaternion.Euler(0, pose.Yaw * (360f / 255f), 0);
        if (!r.Body) return;
        r.From = r.Body!.position;
        r.FromRotation = r.Body.rotation;
        r.Arrived = (r.From - position).sqrMagnitude > 225f ? 0 : Time.unscaledTime;
        if (changed && r.Unit) Enemy.A_HealthChange?.Invoke(r.Unit);
    }

    static void ApplyStatus(Enemy e, Description data)
    {
        if (e.armor != data.Armor || e.armorCurrent != data.Shield || e.armorMax != data.MaxShield)
            e.SetArmor(data.Armor, data.Shield, data.MaxShield);
        if (e.isInvulnerable != data.Invulnerable) e.MakeInvulnerable(data.Invulnerable);
    }

    static void Materialize(EnemyManager manager, Replica r, float now)
    {
        r.Retry = now + .5f;
        var data = r.Data;
        var db = DataManager.Instance;
        if (!db) return;
        var type = db.GetEnemyData(data.Type);
        if (!type) return;
        Enemy unit;
        spawning = true;
        try
        {
            unit = data.Boss
                ? manager.SpawnBoss(data.Type, data.Wave, data.Flags, r.Goal.Position, data.Size)
                : manager.SpawnEnemy(type, r.Goal.Position, data.Wave, true, data.Flags, false, data.Size);
        }
        finally { spawning = false; }
        if (!unit) return;
        r.Unit = unit;
        byLocalId[unit.id] = r;
        r.Body = unit.rb;
        if (r.Body)
        {
            r.WasKinematic = r.Body.isKinematic;
            r.Body.isKinematic = true;
            r.Body.position = r.From = r.Goal.Position;
            r.Body.rotation = r.FromRotation = r.Rotation;
        }
        ApplyStatus(unit, data);
        Enemy.A_HealthChange?.Invoke(unit);
        ReplayAttack(r, unit);
    }

    static void RestoreBody(Replica r)
    {
        if (r.Body) r.Body!.isKinematic = r.WasKinematic;
        r.Body = null;
    }

    static void Retire(uint id, bool died)
    {
        if (!replicas.Remove(id, out var r) || !r.Unit) return;
        var e = r.Unit!;
        byLocalId.Remove(e.id);
        RestoreBody(r);
        if (e.IsDeadOrDyingNextFrame()) return;
        // Let the game run its own event, dissolve, boss and pool callbacks.
        if (died) e.Kill("Coop");
        else e.StartCoroutine(e.Despawn());
    }

    [HarmonyPostfix, HarmonyPatch(typeof(Enemy), nameof(Enemy.InitEnemy))]
    static void Initialized(Enemy __instance, float __6)
    {
        if (Coop.Active && Coop.IsHost)
            sources[__instance.id] = new Source { Unit = __instance, Size = __6 };
    }

    [HarmonyPostfix, HarmonyPatch(typeof(EnemyManager), nameof(EnemyManager.SpawnBoss))]
    static void BossSpawned(Enemy? __result, int __1)
    {
        if (Coop.Active && Coop.IsHost && __result && sources.TryGetValue(__result!.id, out var s))
            s.BossSummoner = __1;
    }

    static void EndSource(uint id, bool died)
    {
        if (sources.Remove(id, out var source) && source.Sent.HasValue)
            removals.Add((id, died));
    }

    [HarmonyPrefix, HarmonyPatch(typeof(Enemy), nameof(Enemy.EnemyDied), typeof(Assets.Scripts.Actors.DamageContainer))]
    static void Died(Enemy __instance)
    {
        if (Coop.Active && Coop.IsHost) EndSource(__instance.id, true);
    }

    [HarmonyPrefix, HarmonyPatch(typeof(EnemyManager), nameof(EnemyManager.RemoveEnemy))]
    static void Removed(Enemy __0)
    {
        if (!Coop.Active || !__0) return;
        if (Coop.IsHost)
        {
            EndSource(__0.id, __0.IsDeadOrDyingNextFrame() || __0.deathFunctionCalled);
        }
        else if (byLocalId.Remove(__0.id, out var r))
        {
            RestoreBody(r);
            r.Unit = null; // Retry if the native pool reclaimed a live replica.
        }
    }

    // Mirror health for UI and ratio-based targeting. Replaying Damage on every
    // peer would run lifesteal, procs and death twice. Never edit hp/controlHp.
    [HarmonyPostfix, HarmonyPatch(typeof(Enemy), nameof(Enemy.GetHpRatio))]
    static void HealthRatio(Enemy __instance, ref float __result)
    {
        if (Client && byLocalId.TryGetValue(__instance.id, out var r) && r.Data.MaxHp > 0)
            __result = Mathf.Clamp01(r.Goal.Hp / r.Data.MaxHp);
    }

    [HarmonyPostfix, HarmonyPatch(typeof(TargetOfInterestPrefab), nameof(TargetOfInterestPrefab.UpdateHp))]
    static void BossHealth(TargetOfInterestPrefab __instance)
    {
        if (!Client || !__instance.enemy || !byLocalId.TryGetValue(__instance.enemy.id, out var r)) return;
        if (__instance.t_hp) __instance.t_hp.text = $"{r.Goal.Hp:0} / {r.Data.MaxHp:0}";
        if (!__instance.hpBar || r.Data.MaxHp <= 0) return;
        var bar = __instance.hpBar.transform;
        var scale = bar.localScale;
        scale.x = Mathf.Clamp01(r.Goal.Hp / r.Data.MaxHp);
        bar.localScale = scale;
    }
}
