using Assets.Scripts.Actors.Player;
using Assets.Scripts.Managers;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MegaBonkMP;

internal static partial class Coop
{
    static readonly System.Random botRoute = new();
    static Transform? botAvatar;
    static Pose botPose;
    static Vector3 botHome, botGoal;
    static bool botRouted;
    static float nextBotPose;

    static void UpdateBotAvatar(SteamLoopback.Pair pair)
    {
        var player = MyPlayer.Instance;
        if (!player || !player.inited) return;
        if (!botRouted)
        {
            botRouted = true;
            botHome = Ground(player.transform.position, player.transform.position.y);
            botGoal = NextStop();
            botPose = new Pose(0, Ground(botHome + new Vector3(6, 0, 2), botHome.y), 0, 100);
        }

        var to = botGoal - botPose.Position;
        to.y = 0;
        if (to.sqrMagnitude < .36f)
        {
            botGoal = NextStop();
            to = botGoal - botPose.Position;
            to.y = 0;
        }
        float yaw = to.sqrMagnitude > .01f ? Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg : botPose.Yaw;
        var next = botPose.Position + to.normalized * Mathf.Min(to.magnitude, 3.6f * Time.unscaledDeltaTime);
        next = Ground(next, botPose.Position.y);
        if (Time.unscaledTime >= nextBotPose)
        {
            nextBotPose = Time.unscaledTime + .05f;
            botPose = ExchangePose(pair, new Pose(botPose.Sequence + 1, next, yaw, 100));
        }
        else botPose = botPose with { Position = next, Yaw = yaw };

        if (!botAvatar) botAvatar = CreateBotBody(botPose.Position);
        if (!botAvatar) return;
        MoveAvatar(botAvatar!, botPose);
        PlayWalk(botAvatar!.GetComponentInChildren<Animator>());
    }

    static Vector3 NextStop()
    {
        double angle = botRoute.NextDouble() * Math.PI * 2;
        double distance = 7 + botRoute.NextDouble() * 11;
        var point = botHome + new Vector3((float)(Math.Cos(angle) * distance), 0, (float)(Math.Sin(angle) * distance));
        return Ground(point, botHome.y);
    }

    static Vector3 Ground(Vector3 point, float fallbackY)
    {
        int mask = GameManager.Instance ? GameManager.Instance.whatIsGround.value : ~0;
        if (Physics.Raycast(point + Vector3.up * 8, Vector3.down, out var hit, 24, mask)) return hit.point;
        point.y = fallbackY;
        return point;
    }

    // Clone the rig already built for the local player. Instantiating a character
    // prefab would run MyPlayer.Awake and replace the real player.
    static Transform CreateBotBody(Vector3 position)
    {
        var player = MyPlayer.Instance;
        Transform? rig = null;
        var skin = player ? player.GetComponentInChildren<SkinnedMeshRenderer>() : null;
        if (player != null && skin != null)
        {
            var node = skin.transform;
            while (node.parent != null && node.parent != player.transform) node = node.parent;
            if (node != player.transform && !node.GetComponent<MyPlayer>()) rig = node;
        }
        GameObject body;
        if (rig)
        {
            body = Object.Instantiate(rig!.gameObject, position, Quaternion.identity);
            foreach (var collider in body.GetComponentsInChildren<Collider>(true)) collider.enabled = false;
            foreach (var behaviour in body.GetComponentsInChildren<Behaviour>(true))
                if (behaviour is not Animator) behaviour.enabled = false;
            foreach (var particles in body.GetComponentsInChildren<ParticleSystem>(true))
                particles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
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

    static void PlayWalk(Animator? animator)
    {
        if (!animator || !animator!.runtimeAnimatorController) return;
        try
        {
            foreach (var parameter in animator.parameters)
            {
                if (parameter.type == AnimatorControllerParameterType.Float &&
                    parameter.name.Contains("peed", StringComparison.OrdinalIgnoreCase))
                    animator.SetFloat(parameter.name, 1);
                else if (parameter.type == AnimatorControllerParameterType.Bool &&
                    (parameter.name.Contains("ov", StringComparison.OrdinalIgnoreCase) ||
                     parameter.name.Contains("alk", StringComparison.OrdinalIgnoreCase)))
                    animator.SetBool(parameter.name, true);
            }
        }
        catch (Exception ex) { Log("Test Player [BOT] animation: " + ex.Message); }
    }

    static Pose ExchangePose(SteamLoopback.Pair pair, Pose sample)
    {
        // Zero is a local-only marker. The data never enters the Steam lobby
        // packet handler and is never forwarded to other players.
        var bytes = pair.ToHost(Encode(Position, w => sample.Write(w, 0)));
        using var reader = new BinaryReader(new MemoryStream(bytes, false));
        if (reader.ReadUInt32() != round || reader.ReadInt32() != Stage ||
            reader.ReadByte() != Position || reader.ReadUInt64() != 0)
            throw new InvalidDataException("Unexpected local bot packet.");
        var pose = Pose.Read(reader);
        if (!pose.Valid || pose.Sequence != sample.Sequence) throw new InvalidDataException("Invalid local bot pose.");
        return pose;
    }

    static void ClearBotAvatar()
    {
        if (botAvatar) Object.Destroy(botAvatar!.gameObject);
        botAvatar = null;
        botRouted = false;
        botHome = botGoal = Vector3.zero;
        nextBotPose = 0;
        botPose = default;
    }
}
