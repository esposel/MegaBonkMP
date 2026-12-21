using Assets.Scripts.Actors.Player;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MegaBonkMP;

internal static partial class Coop
{
    const byte Position = 10, Choice = 11, Death = 12, Door = 13;
    static readonly Dictionary<ulong, Transform> avatars = new();
    internal static IReadOnlyDictionary<ulong, Transform> Avatars => avatars;
    static readonly Dictionary<ulong, Pose> targets = new();
    static readonly HashSet<ulong> dead = new();
    static readonly HashSet<ulong> crossing = new();
    static readonly ChoiceTimer choices = new();
    static uint serial;
    static float nextPosition;
    internal static bool Dead => Active && dead.Contains(Self);
    internal static bool ChoosingNow => Active && choices.Open(Self);
    static float ProtectionLeft => choices.Remaining(Self, Time.unscaledTime);
    internal static bool Protected => Active && (!InStage || Dead || ProtectionLeft > 0);
    internal static bool CanAttack(ulong id) => InStage && !dead.Contains(id) && !choices.Open(id);
    internal static bool Targetable(ulong id) => InStage && !dead.Contains(id) &&
        choices.Remaining(id, Time.unscaledTime) <= 0;

    readonly record struct Pose(uint Sequence, Vector3 Position, float Yaw, byte Health, View CameraView = default)
    {
        internal float Arrived { get; init; }

        internal void Write(BinaryWriter w, ulong id)
        {
            w.Write(id); w.Write(Sequence);
            w.Write(Position.x); w.Write(Position.y); w.Write(Position.z);
            w.Write(Yaw); w.Write(Health);
            CameraView.Write(w);
        }

        internal static Pose Read(BinaryReader r) => new Pose(r.ReadUInt32(),
            new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle()), r.ReadSingle(), r.ReadByte(), View.Read(r))
            { Arrived = Time.unscaledTime };

        internal bool Valid => Position.sqrMagnitude < 1e10f && Yaw is >= -360 and <= 360 && Health <= 100;
    }

    static void ClearPlayers(bool newRun)
    {
        StopSpectating();
        ClearBotAvatar();
        foreach (var avatar in avatars.Values) DestroyAvatar(avatar);
        avatars.Clear();
        targets.Clear();
        if (newRun)
        {
            dead.Clear();
            crossing.Clear();
        }
        choices.Clear();
        timeWarned = false;
        serial = 0;
        nextPosition = 0;
    }

    internal static void Choosing(bool active)
    {
        if (!InStage || (active && Dead) || active == ChoosingNow) return;
        choices.Set(Self, active, Time.unscaledTime);
        void Write(BinaryWriter w) { w.Write(Self); w.Write(active); }
        if (IsHost) Broadcast(Choice, Write);
        else SendHost(Choice, Write);
    }

    internal static void PlayerDied()
    {
        if (!InStage || ending || !dead.Add(Self)) return;
        choices.Set(Self, false, 0);
        if (IsHost) Broadcast(Death, w => w.Write(Self));
        else SendHost(Death, w => w.Write(Self));
    }

    static void SendPlayerState(ulong peer)
    {
        foreach (var id in Everyone)
        {
            if (id == peer) continue;
            if (dead.Contains(id)) SendGuest(peer, Death, w => w.Write(id));
            else if (choices.Open(id)) SendGuest(peer, Choice, w => { w.Write(id); w.Write(true); });
        }
    }

    // Enemies chasing a marker that is about to disappear would keep a dead
    // Transform and throw every physics step. Point them back at the local player.
    static void DestroyAvatar(Transform? avatar)
    {
        if (!avatar) return;
        Enemies.Release(avatar!);
        Object.Destroy(avatar!.gameObject);
    }

    static void RemovePlayer(ulong id)
    {
        crossing.Remove(id);
        if (avatars.Remove(id, out var avatar)) DestroyAvatar(avatar);
        targets.Remove(id);
        choices.Set(id, false, 0);
        dead.Remove(id);
    }

    // Stage loading clears run.Playing. Don't count lobby-only members as alive,
    // but give teammates who actually reached the portal time to load the map.
    static void RememberSurvivors()
    {
        crossing.Clear();
        foreach (ulong id in run)
            if (!dead.Contains(id) && IsLinked(id)) crossing.Add(id);
    }

    static void TickPlayers()
    {
        KeepTimeRunning();
        if (IsHost)
        {
            if (crossing.Count != 0)
            {
                if (Time.unscaledTime > loadDeadline) crossing.Clear();
                else crossing.RemoveWhere(id => run.Playing(id) || !IsLinked(id));
            }
            bool alive = !Dead || crossing.Count > 0;
            foreach (var id in run)
            {
                if (!IsLinked(id))
                {
                    run.Remove(id);
                    RemovePlayer(id);
                    Announce($"{NameOf(id)} disconnected.", "The run continues without them.");
                }
                else if (!dead.Contains(id)) alive = true;
            }
            // A guest in character selection isn't a surviving teammate.
            if (!alive) { GameOver(); return; }
        }
        else
        {
            foreach (var id in targets.Keys)
                if (!IsMember(id)) RemovePlayer(id);
        }
        var player = MyPlayer.Instance;
        if (!Dead && player && player.inited && Time.unscaledTime >= nextPosition)
        {
            nextPosition = Time.unscaledTime + .05f;
            var position = player.transform.position;
            var pose = new Pose(++serial, position, player.transform.eulerAngles.y,
                (byte)Math.Clamp(Math.Ceiling(100 * player.inventory.playerHealth.GetHpRatio()), 0, 100),
                View.Capture(position));
            if (IsHost) Broadcast(Position, w => pose.Write(w, Self), false);
            else SendHost(Position, w => pose.Write(w, Self), false);
        }
        foreach (var (id, pose) in targets)
        {
            if (!avatars.TryGetValue(id, out var t) || !t)
            {
                // The bot gets the cloned character model; other guests the marker.
                t = avatars[id] = id == BotPeer ? (botAvatar = CreateBotBody(pose.Position))
                    : CreateAvatar(Room.Name(id), id == Host ? Color.yellow : Color.cyan, pose.Position);
            }
            t.gameObject.SetActive(!dead.Contains(id));
            MoveAvatar(t, pose);
        }
    }

    // The game's death sequence slows time and finishes it in GameManager.OnDied,
    // which co-op skips. The host simulates the shared world, so a dead player's
    // game must keep running for teammates and the spectator view.
    static bool timeWarned;

    static void KeepTimeRunning()
    {
        if (!Dead || ending || heldScale != null || Time.timeScale >= .99f) return;
        if (!timeWarned)
        {
            timeWarned = true;
            Log($"Dead player: time scale {Time.timeScale:0.##} restored to 1 so the stage keeps running.");
        }
        try { Assets.Scripts.Utility.MyTime.SetTimeScale(1f, 0f); }
        catch (Exception ex) { Log("Time scale restore: " + ex.Message); }
        Time.timeScale = 1;
    }

    static Transform CreateAvatar(string name, Color color, Vector3 position)
    {
        var obj = GameObject.CreatePrimitive(PrimitiveType.Capsule);
        obj.name = "Coop • " + name;
        obj.GetComponent<Collider>().enabled = false;
        obj.GetComponent<Renderer>().material.color = color;
        obj.transform.position = position;
        return obj.transform;
    }

    static void MoveAvatar(Transform avatar, Pose pose)
    {
        avatar.position = Vector3.Lerp(avatar.position, pose.Position, Time.unscaledDeltaTime * 18);
        avatar.rotation = Quaternion.Slerp(avatar.rotation, Quaternion.Euler(0, pose.Yaw, 0), Time.unscaledDeltaTime * 14);
    }

    internal static void DrawPlayers()
    {
        if (!InStage || avatars.Count == 0) return;
        var camera = Camera.main;
        if (!camera) return;
        foreach (var (id, avatar) in avatars)
        {
            if (!avatar || dead.Contains(id) || id == Watching) continue;
            string status = choices.Open(id) ? "Choosing" : $"{targets[id].Health}%";
            DrawTag(camera, avatar, NameOf(id), status);
        }
    }

    static void DrawTag(Camera camera, Transform avatar, string name, string status)
    {
        var p = camera.WorldToScreenPoint(avatar.position + Vector3.up * 1.6f);
        if (p.z > 0) GUI.Box(new Rect(p.x - 98, Screen.height - p.y, 196, 23), $"{name}  •  {status}");
    }

    internal static void RequestDoor(byte type) => SendHost(Door, w => w.Write(type));

    static void ReadPlayer(ulong peer, byte kind, BinaryReader r)
    {
        if (kind == Door)
        {
            if (IsHost && Dead && CanAttack(peer) && avatars.TryGetValue(peer, out var t) && t)
                WorldHooks.UseDoor(r.ReadByte(), t.position);
            return;
        }
        ulong id = r.ReadUInt64();
        if (!IsHost && kind == Retired)
        {
            if (id != Self && id != Host) RemovePlayer(id);
            return;
        }
        if (IsHost ? id != peer : !IsMember(id)) return;
        if (id == Self || dead.Contains(id)) return;
        switch (kind)
        {
            case Position:
                var pose = Pose.Read(r);
                if (!pose.Valid || (targets.TryGetValue(id, out var prior) && prior.Sequence >= pose.Sequence)) return;
                targets[id] = pose;
                if (IsHost) Broadcast(Position, w => pose.Write(w, id), false);
                break;
            case Choice:
                bool active = r.ReadBoolean();
                choices.Set(id, active, Time.unscaledTime);
                if (IsHost) Broadcast(Choice, w => { w.Write(id); w.Write(active); });
                break;
            case Death:
                choices.Set(id, false, 0);
                if (dead.Add(id) && IsHost) Broadcast(Death, w => w.Write(id));
                break;
        }
    }
}
