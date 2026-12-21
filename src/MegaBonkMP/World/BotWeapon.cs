using Assets.Scripts.Inventory__Items__Pickups.Weapons.Attacks;
using Assets.Scripts.Actors.Enemies;
using Assets.Scripts.Actors.Player;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MegaBonkMP;

// Test Player [BOT] fights with its character's starting weapon (the monkey's
// banana). It only copies the weapon's stats and projectile look: the game's
// own weapon scripts are tied to the real player and never run for the bot.
internal static partial class Coop
{
    const float BotAttackRange = 16, BotHitReach = 1.1f, BotHandHeight = 1.1f, BotThrowLife = 4;

    sealed class BotThrow
    {
        internal Transform Body = null!;
        internal Transform? Spin;
        internal Enemy? Target;
        internal Vector3 Aim;
        internal bool Returning;
        internal float Expires;
        internal readonly HashSet<uint> Hit = new();
    }

    static readonly List<BotThrow> botThrows = new();
    static readonly List<uint> botStruck = new();
    static readonly List<(uint Id, float Amount, Vector3 Direction, float Knockback, bool Crit, byte Element)> botHits = new();
    static uint botHitSequence;

    static void FlushBotHits()
    {
        for (int i = 0; i < botHits.Count; i += Enemies.MaxHitsPerPacket)
        {
            int start = i, count = Math.Min(Enemies.MaxHitsPerPacket, botHits.Count - i);
            uint seq = ++botHitSequence;
            BotSend(Enemies.HitsKind, Stage, w => Enemies.WriteHits(w, seq, botHits, start, count));
        }
        botHits.Clear();
    }
    static WeaponData? botWeapon;
    static GameObject? botHolder, botProjectile;
    static bool botWeaponReady;
    static float botNextAttack;

    static void TickBotWeapon(MyPlayer player, float now, float dt)
    {
        if (!botWeaponReady) PrepareBotWeapon(player);
        if (botWeapon == null) return;
        var hand = botPose.Position + Vector3.up * BotHandHeight;
        float speed = Mathf.Clamp(botWeapon.projectileSpeed > 0 ? botWeapon.projectileSpeed : 18, 10, 35);

        if (now >= botNextAttack && botHealth > 0)
        {
            var target = Enemies.Nearest(botPose.Position, BotAttackRange);
            if (target != null)
            {
                float cooldown = botWeapon.endCooldown > .2f ? botWeapon.endCooldown : 1.2f;
                botNextAttack = now + cooldown;
                int count = Mathf.Clamp(botWeapon.projectiles, 1, 3);
                for (int i = 0; i < count; i++) Throw(hand, target, i - (count - 1) * .5f, now);
                // Face the throw.
                var look = target.transform.position - botPose.Position;
                if (look.sqrMagnitude > .01f) botYaw = Mathf.Atan2(look.x, look.z) * Mathf.Rad2Deg;
            }
        }

        for (int i = botThrows.Count - 1; i >= 0; i--)
        {
            var t = botThrows[i];
            if (!t.Body || now > t.Expires)
            {
                DropThrow(i);
                continue;
            }
            var position = t.Body.position;
            Vector3 goal;
            if (!t.Returning)
            {
                if (t.Target != null && t.Target && !t.Target.IsDeadOrDyingNextFrame())
                    t.Aim = t.Target.transform.position + Vector3.up * .8f;
                goal = t.Aim;
                if ((goal - position).sqrMagnitude < .36f) t.Returning = true;
            }
            else
            {
                goal = hand;
                if ((goal - position).sqrMagnitude < .5f)
                {
                    DropThrow(i);
                    continue;
                }
            }
            var next = Vector3.MoveTowards(position, goal, speed * (t.Returning ? 1.15f : 1) * dt);
            var direction = next - position;
            t.Body.position = next;
            if (direction.sqrMagnitude > 1e-6f) t.Body.rotation = Quaternion.LookRotation(direction);
            if (t.Spin) t.Spin!.Rotate(0, 0, 1080 * dt, Space.Self);
            // Like the banana, it hits every enemy along the way out and back, once each.
            botStruck.Clear();
            Enemies.BotScan(next, BotHitReach, t.Hit, botStruck);
            var heading = direction.sqrMagnitude > 1e-6f ? direction.normalized : Vector3.forward;
            foreach (uint id in botStruck)
            {
                if (botHits.Count >= 256) break;
                bool crit = UnityEngine.Random.value < botWeapon.critChance;
                float damage = (botWeapon.damage > 0 ? botWeapon.damage : 8) * (crit ? 2 : 1);
                botHits.Add((id, damage, heading, Mathf.Clamp(botWeapon.knockback, 0, 100), crit, (byte)botWeapon.element));
            }
        }
    }

    static void Throw(Vector3 hand, Enemy target, float spread, float now)
    {
        GameObject body;
        if (botProjectile)
        {
            body = Object.Instantiate(botProjectile!);
            body.transform.SetParent(null, false);
            body.SetActive(true);
            foreach (var trail in body.GetComponentsInChildren<TrailRenderer>(true)) trail.Clear();
        }
        else
        {
            body = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            body.GetComponent<Collider>().enabled = false;
            body.GetComponent<Renderer>().material.color = new Color(1, .85f, .1f);
            body.transform.localScale = new Vector3(.25f, .4f, .25f);
        }
        body.name = "Coop • Bot throw";
        var side = Quaternion.Euler(0, botYaw + 90, 0) * Vector3.forward;
        body.transform.position = hand + side * spread * .5f;
        var spin = body.transform.childCount > 0 ? body.transform.GetChild(0) : null;
        botThrows.Add(new BotThrow
        {
            Body = body.transform, Spin = spin, Target = target,
            Aim = target.transform.position + Vector3.up * .8f + side * spread * 1.5f,
            Expires = now + BotThrowLife
        });
    }

    static void DropThrow(int index)
    {
        var t = botThrows[index];
        botThrows.RemoveAt(index);
        if (t.Body) Object.Destroy(t.Body.gameObject);
    }

    static void PrepareBotWeapon(MyPlayer player)
    {
        botWeaponReady = true;
        try
        {
            var inventory = player.inventory;
            botWeapon = inventory != null && inventory.characterData != null ? inventory.characterData.weapon : null;
            if (botWeapon == null)
            {
                Log("Test Player [BOT] has no starting weapon.");
                return;
            }
            var attack = botWeapon.attack ? botWeapon.attack.GetComponent<WeaponAttack>() : null;
            var prefab = attack != null ? attack.prefabProjectile : null;
            if (prefab == null) return;
            // Instantiate under an inactive holder so no game script wakes up, then
            // keep only what draws the projectile.
            botHolder = new GameObject("Coop • Bot weapon");
            botHolder.SetActive(false);
            var copy = Object.Instantiate(prefab, botHolder.transform);
            foreach (var behaviour in copy.GetComponentsInChildren<MonoBehaviour>(true)) Object.DestroyImmediate(behaviour);
            foreach (var collider in copy.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(collider);
            foreach (var body in copy.GetComponentsInChildren<Rigidbody>(true)) Object.DestroyImmediate(body);
            foreach (var audio in copy.GetComponentsInChildren<AudioSource>(true)) Object.DestroyImmediate(audio);
            copy.transform.localPosition = Vector3.zero;
            botProjectile = copy;
        }
        catch (Exception ex)
        {
            botProjectile = null;
            Log("Test Player [BOT] weapon look unavailable: " + ex.Message);
        }
    }

    static void ClearBotWeapon()
    {
        for (int i = botThrows.Count - 1; i >= 0; i--) DropThrow(i);
        if (botHolder) Object.Destroy(botHolder!);
        botHolder = botProjectile = null;
        botWeapon = null;
        botWeaponReady = false;
        botNextAttack = 0;
    }
}
