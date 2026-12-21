using Assets.Scripts.Actors.Player;
using Assets.Scripts.Inventory__Items__Pickups.Chests;
using Assets.Scripts.Managers;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MegaBonkMP;

internal static partial class Coop
{
    const float BotRunSpeed = 5.5f, BotAcceleration = 14, BotTurnSpeed = 600, BotChestRange = 80;
    const float BotHitRadius = 1.6f, BotHitInterval = .5f, BotHitDamage = 4, BotRegenDelay = 3, BotRegen = 6;
    const float BotRadius = .4f, BotStepHeight = .45f, BotSkin = .05f, BotMaxSlope = .6f, BotFlashTime = .12f;
    static readonly System.Random botRoute = new();
    static Transform? botAvatar;
    static Animator? botAnimator;
    static Pose botPose;
    static Vector3 botGoal, botVelocity;
    static float botYaw, botHealth, botPauseUntil, botNextHit, botLastHurt, botBlocked, botGoalSet, botFlashUntil;
    static bool botRouted, botMoving;
    static readonly HashSet<int> botVisited = new();
    static List<Transform> botChests = new();
    static float botNextChestScan;
    static float nextBotPose;

    // The bot's "game": it decides where to go locally, like a guest's own
    // process, and the host learns about it only through guest packets.
    static void UpdateBotAvatar()
    {
        var player = MyPlayer.Instance;
        if (!player || !player.inited || dead.Contains(BotPeer)) return;
        float dt = Mathf.Min(Time.deltaTime, .1f);
        float now = Time.time;
        int mask = ObstacleMask(player);
        if (!botRouted)
        {
            // Guests start the stage at the same spawn as the host. After that the
            // bot plays its own game and never gets moved back.
            var spawn = player.transform.position;
            botRouted = true;
            botHealth = 100;
            botPose = new Pose(0, SpotNear(spawn, 2, 4, mask), 0, 100);
            botGoal = NextGoal(mask, Vector3.zero);
            botVelocity = Vector3.zero;
            botYaw = 0;
        }

        // Reached the goal: look around for a moment, then pick the next one.
        // Walked into something: choose a new direction away from it.
        var flat = botGoal - botPose.Position;
        flat.y = 0;
        if ((flat.sqrMagnitude < .5f && botPauseUntil <= now) || botBlocked > .6f)
        {
            var avoid = Vector3.zero;
            if (botBlocked > .6f) avoid = flat.sqrMagnitude > .01f ? flat.normalized : Vector3.zero;
            else botPauseUntil = now + .4f + (float)botRoute.NextDouble() * 1.4f;
            botGoal = NextGoal(mask, avoid);
            botGoalSet = now;
            botBlocked = 0;
        }

        flat = botGoal - botPose.Position;
        flat.y = 0;
        // Standing still with the reward screen open, as a real player would.
        bool waiting = botPauseUntil > now || choices.Open(BotPeer);
        // Ease into the goal instead of stopping dead on it.
        float wanted = waiting ? 0 : Mathf.Min(BotRunSpeed, flat.magnitude * 3);
        var desired = flat.sqrMagnitude > .0001f ? flat.normalized * wanted : Vector3.zero;
        botVelocity = Vector3.MoveTowards(botVelocity, desired, BotAcceleration * dt);

        var step = Collide(botPose.Position, botVelocity * dt, mask);
        if (botVelocity.sqrMagnitude > .25f && step.sqrMagnitude < botVelocity.sqrMagnitude * dt * dt * .25f) botBlocked += dt;
        else botBlocked = Mathf.Max(0, botBlocked - dt);
        botVelocity = dt > 0 ? step / dt : Vector3.zero;

        if (botVelocity.sqrMagnitude > .04f)
            botYaw = Mathf.MoveTowardsAngle(botYaw, Mathf.Atan2(botVelocity.x, botVelocity.z) * Mathf.Rad2Deg, BotTurnSpeed * dt);
        botYaw = Mathf.Repeat(botYaw + 180, 360) - 180;
        botMoving = botVelocity.sqrMagnitude > .25f;

        var next = botPose.Position + step;
        // Probe from just above the feet, so the top of a wall or a tree never counts as floor.
        if (Physics.Raycast(new Vector3(next.x, botPose.Position.y + BotStepHeight, next.z), Vector3.down,
            out var floor, 30, GroundMask(), QueryTriggerInteraction.Ignore))
            // Follow slopes smoothly. Small steps are absorbed instead of snapping.
            next.y = Mathf.Lerp(botPose.Position.y, floor.point.y, 1 - Mathf.Exp(-20 * dt));

        byte health = (byte)Mathf.Clamp(Mathf.CeilToInt(botHealth), 0, 100);
        botPose = botPose with { Position = next, Yaw = botYaw, Health = health };
        // Same rate and packet as TickPlayers sends for a real guest.
        if (Time.unscaledTime >= nextBotPose)
        {
            nextBotPose = Time.unscaledTime + .05f;
            // A third-person camera behind the bot, so spectators see what a player would.
            var camera = new View(Quaternion.Euler(0, botYaw, 0) * new Vector3(0, 7, -9), new Vector3(32, botYaw, 0), 60);
            var pose = new Pose(++botSerial, next, botYaw, health, camera);
            BotSend(Position, Stage, w => pose.Write(w, BotPeer), false);
        }
        if (!HurtBot(now)) return;
        TickBotChoice();

        // The body is the host's avatar for this peer, moved by received poses.
        TickBotFlash(now);
        AnimateBot(player);
        if (!choices.Open(BotPeer)) TickBotWeapon(player, now, dt);
        FlushBotHits();
    }

    // Slide along walls, rocks and steep slopes instead of entering them.
    static Vector3 Collide(Vector3 feet, Vector3 step, int mask)
    {
        var origin = feet + Vector3.up * (BotRadius + BotStepHeight);
        for (int i = 0; i < 2; i++)
        {
            float length = step.magnitude;
            if (length < 1e-5f) return Vector3.zero;
            if (!Physics.SphereCast(origin, BotRadius, step / length, out var hit, length + BotSkin, mask,
                QueryTriggerInteraction.Ignore) || hit.normal.y >= BotMaxSlope) return step;
            var wall = hit.normal;
            wall.y = 0;
            if (wall.sqrMagnitude < 1e-4f) return Vector3.zero;
            step = Vector3.ProjectOnPlane(step, wall.normalized);
            step.y = 0;
        }
        return Vector3.zero;
    }

    // Like a player exploring: sometimes head for a chest it hasn't visited,
    // otherwise run somewhere new on the map, all from where the bot is.
    static Vector3 NextGoal(int mask, Vector3 avoid)
    {
        var from = botPose.Position;
        if (avoid == Vector3.zero && botRoute.NextDouble() < .35 && NearestChest(from) is Transform chest)
        {
            botVisited.Add(chest.GetInstanceID());
            var front = chest.position + (from - chest.position).normalized * 1.2f;
            return new Vector3(front.x, chest.position.y, front.z);
        }
        return SpotNear(from, 8, 26, mask, avoid);
    }

    static Transform? NearestChest(Vector3 from)
    {
        if (Time.time >= botNextChestScan)
        {
            botNextChestScan = Time.time + 10;
            botChests = Object.FindObjectsOfType<InteractableChest>()
                .Where(c => c && c.gameObject.activeInHierarchy).Select(c => c.transform).ToList();
        }
        Transform? best = null;
        float distance = BotChestRange * BotChestRange;
        foreach (var chest in botChests)
        {
            if (!chest || botVisited.Contains(chest.GetInstanceID())) continue;
            float d = (chest.position - from).sqrMagnitude;
            if (d >= distance || Mathf.Abs(chest.position.y - from.y) > 6) continue;
            best = chest;
            distance = d;
        }
        return best;
    }

    // A point the bot can walk to: on the floor, near its height, in a straight
    // line from where it stands, and not back toward the wall it just hit.
    static Vector3 SpotNear(Vector3 around, float min, float max, int mask, Vector3 avoid = default)
    {
        var eye = around + Vector3.up;
        for (int i = 0; i < 12; i++)
        {
            double angle = botRoute.NextDouble() * Math.PI * 2;
            double distance = min + botRoute.NextDouble() * (max - min);
            var heading = new Vector3((float)Math.Cos(angle), 0, (float)Math.Sin(angle));
            if (avoid != Vector3.zero && i < 8 && Vector3.Dot(heading, avoid) > .3f) continue;
            var probe = new Vector3(around.x + heading.x * (float)distance, around.y + 3, around.z + heading.z * (float)distance);
            if (!Physics.Raycast(probe, Vector3.down, out var floor, 10, GroundMask(), QueryTriggerInteraction.Ignore) ||
                floor.normal.y < BotMaxSlope || Mathf.Abs(floor.point.y - around.y) > 2.5f) continue;
            var spot = floor.point;
            var target = spot + Vector3.up;
            if (Physics.SphereCast(eye, BotRadius, (target - eye).normalized, out _, (target - eye).magnitude, mask,
                QueryTriggerInteraction.Ignore)) continue;
            return spot;
        }
        return around;
    }

    // Anything solid except players and enemies. Pickups and hitboxes are triggers.
    static int ObstacleMask(MyPlayer player)
    {
        int mask = Physics.DefaultRaycastLayers & ~(1 << player.gameObject.layer);
        if (PlayerMovement.Instance) mask &= ~(1 << PlayerMovement.Instance.gameObject.layer);
        foreach (int layer in Enemies.Layers) mask &= ~(1 << layer);
        return mask | GroundMask();
    }

    static int GroundMask() => GameManager.Instance ? GameManager.Instance.whatIsGround.value : Physics.DefaultRaycastLayers;

    // A guest's own game decides the damage it takes. The host only sees the
    // health in its poses and the Death packet. False once the bot is down.
    static bool HurtBot(float now)
    {
        if (now < botNextHit) return true;
        botNextHit = now + BotHitInterval;
        int touching = Enemies.CountNear(botPose.Position, BotHitRadius);
        if (touching > 0)
        {
            botHealth -= touching * BotHitDamage;
            botLastHurt = now;
            FlashBot(now);
        }
        else if (now - botLastHurt > BotRegenDelay) botHealth = Mathf.Min(100, botHealth + BotRegen * BotHitInterval);
        if (botHealth > 0) return true;
        botHealth = 0;
        BotSend(Death, Stage, w => w.Write(BotPeer));
        Log("Test Player [BOT] died. It stays down for the rest of the run, like a real player.");
        return false;
    }

    // Clone the rig already built for the local player. Instantiating a character
    // prefab would run MyPlayer.Awake and replace the real player.
    static Transform CreateBotBody(Vector3 position)
    {
        var player = MyPlayer.Instance;
        Transform? rig = null;
        if (player != null)
        {
            // Prefer the node that holds the Animator so the clone can animate.
            var animator = player.playerRenderer ? player.playerRenderer.animator : null;
            Component? anchor = animator != null ? animator : player.GetComponentInChildren<SkinnedMeshRenderer>();
            if (anchor != null)
            {
                var node = anchor.transform;
                while (node.parent != null && node.parent != player.transform) node = node.parent;
                if (node != player.transform && !node.GetComponent<MyPlayer>()) rig = node;
            }
        }
        GameObject body;
        if (rig)
        {
            // Clone under an inactive holder so no Awake/OnEnable runs. The rig
            // carries the real PlayerRenderer, which would subscribe to the host's
            // damage, status effects and death and paint the bot with them.
            var holder = new GameObject("Coop • bot rig");
            holder.SetActive(false);
            body = Object.Instantiate(rig!.gameObject, holder.transform);
            foreach (var script in body.GetComponentsInChildren<MonoBehaviour>(true))
                try { Object.DestroyImmediate(script); } catch { }
            foreach (var collider in body.GetComponentsInChildren<Collider>(true))
                try { Object.DestroyImmediate(collider); } catch { }
            foreach (var rigid in body.GetComponentsInChildren<Rigidbody>(true))
                try { Object.DestroyImmediate(rigid); } catch { }
            foreach (var particles in body.GetComponentsInChildren<ParticleSystem>(true))
                particles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            body.transform.SetParent(null, false);
            body.transform.SetPositionAndRotation(position, Quaternion.identity);
            Object.Destroy(holder);
            body.SetActive(true);
            IsolateMaterials(body, player!.playerRenderer);
            botAnimator = body.GetComponentInChildren<Animator>();
            if (botAnimator)
            {
                botAnimator!.enabled = true;
                botAnimator.applyRootMotion = false;
                botAnimator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            }
            else Log("Test Player [BOT] has no animator on the cloned model.");
        }
        else
        {
            body = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            body.GetComponent<Collider>().enabled = false;
            Log("Test Player [BOT] character model unavailable.");
        }
        body.name = "Coop • " + BotName;
        body.transform.position = position;
        return body.transform;
    }

    // The rig's controller reads these parameters (PlayerRenderer sets them on the
    // real player). Animator.GetParameter is stripped from this build, so set
    // them by name. Write only on change: a missing name logs a Unity warning.
    static readonly int MovingParam = Animator.StringToHash("moving"),
        GroundedParam = Animator.StringToHash("grounded"), JumpingParam = Animator.StringToHash("jumping");
    static bool? botAnimMoving;
    static bool botAnimFailed;

    static void AnimateBot(MyPlayer player)
    {
        var animator = botAnimator;
        if (botAnimFailed || animator == null || !animator.runtimeAnimatorController) return;
        try
        {
            if (botAnimMoving == null)
            {
                animator.SetBool(GroundedParam, true);
                animator.SetBool(JumpingParam, false);
            }
            if (botAnimMoving != botMoving)
            {
                animator.SetBool(MovingParam, botMoving);
                botAnimMoving = botMoving;
            }
            // Match the host's playback rate so steps line up with the ground speed.
            var real = player.playerRenderer ? player.playerRenderer.animator : null;
            animator.speed = real != null && real.speed > 0 ? real.speed : 1;
        }
        catch (Exception ex)
        {
            botAnimFailed = true;
            Log("Test Player [BOT] animation skipped: " + ex.Message);
        }
    }

    static void ResetBotAnimation()
    {
        botAnimMoving = null;
        botAnimFailed = false;
    }

    // The clone starts with the host's material instances, so the host's damage
    // flash and status tints would show on the bot too. Give it its own copies of
    // the normal materials. The bot flashes only when it is hit.
    static readonly List<(Renderer Renderer, Il2CppReferenceArray<Material> Normal)> botLooks = new();
    static readonly List<Material> botOwned = new();
    static Material? botFlash;

    static void IsolateMaterials(GameObject body, PlayerRenderer? source)
    {
        Material? flash = source ? source!.damageFlash : null;
        var active = source ? source!.activeMaterials : null;
        foreach (var renderer in body.GetComponentsInChildren<Renderer>(true))
        {
            var shared = renderer.sharedMaterials;
            if (shared == null) continue;
            var kept = new List<Material>(shared.Length);
            for (int i = 0; i < shared.Length; i++)
            {
                var material = shared[i];
                // Outline mask/fill materials belong to the host's highlight, not the bot.
                if (material != null && material.shader != null &&
                    material.shader.name.Contains("Outline", StringComparison.OrdinalIgnoreCase)) continue;
                if (material != null && flash != null && material.Pointer == flash.Pointer)
                    material = active != null && i < active.Length && active[i] != null ? active[i] : source!.defaultMaterial;
                if (material == null) continue;
                var copy = new Material(material);
                botOwned.Add(copy);
                kept.Add(copy);
            }
            if (kept.Count == 0) continue;
            var normal = new Il2CppReferenceArray<Material>(kept.Count);
            for (int i = 0; i < kept.Count; i++) normal[i] = kept[i];
            renderer.sharedMaterials = normal;
            botLooks.Add((renderer, normal));
        }
        if (flash != null)
        {
            botFlash = new Material(flash);
            botOwned.Add(botFlash);
        }
    }

    static void FlashBot(float now)
    {
        if (botFlash == null || botLooks.Count == 0) return;
        if (botFlashUntil <= now)
            foreach (var (renderer, normal) in botLooks)
            {
                if (!renderer) continue;
                var flashed = new Il2CppReferenceArray<Material>(normal.Length);
                for (int i = 0; i < normal.Length; i++) flashed[i] = botFlash;
                renderer.sharedMaterials = flashed;
            }
        botFlashUntil = now + BotFlashTime;
    }

    static void TickBotFlash(float now)
    {
        if (botFlashUntil <= 0 || now < botFlashUntil) return;
        botFlashUntil = 0;
        foreach (var (renderer, normal) in botLooks)
            if (renderer) renderer.sharedMaterials = normal;
    }

    static void ClearBotAvatar()
    {
        ClearBotWeapon();
        foreach (var material in botOwned) if (material) Object.Destroy(material);
        botOwned.Clear();
        botLooks.Clear();
        botFlash = null;
        DestroyAvatar(botAvatar);
        botAvatar = null;
        botAnimator = null;
        botRouted = botMoving = false;
        botGoal = botVelocity = Vector3.zero;
        botYaw = botHealth = botPauseUntil = botNextHit = botLastHurt = botBlocked = botGoalSet = botFlashUntil = 0;
        nextBotPose = 0;
        botPose = default;
        botHits.Clear();
        botVisited.Clear();
        botChests.Clear();
        botNextChestScan = 0;
        ResetBotAnimation();
    }
}
