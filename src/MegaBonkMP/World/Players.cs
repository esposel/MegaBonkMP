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
    internal static bool Ending => ending;

    readonly record struct Pose(uint Sequence, Vector3 Position, float Yaw, byte Health)
    {
        internal void Write(BinaryWriter w, ulong id)
        {
            w.Write(id); w.Write(Sequence);
            w.Write(Position.x); w.Write(Position.y); w.Write(Position.z);
            w.Write(Yaw); w.Write(Health);
        }

        internal static Pose Read(BinaryReader r) => new(r.ReadUInt32(),
            new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle()), r.ReadSingle(), r.ReadByte());

        internal bool Valid => Position.sqrMagnitude < 1e10f && Yaw is >= -360 and <= 360 && Health <= 100;
    }

    static void ClearPlayers()
    {
        foreach (var avatar in avatars.Values) if (avatar) Object.Destroy(avatar.gameObject);
        avatars.Clear();
        targets.Clear();
        dead.Clear();
        choices.Clear();
        serial = 0;
        nextPosition = 0;
    }

    internal static void Choosing(bool active)
    {
        if (!InStage || active == ChoosingNow) return;
        choices.Set(Self, active, Time.unscaledTime);
        void Write(BinaryWriter w) { w.Write(Self); w.Write(active); }
        if (IsHost) Broadcast(Choice, Write);
        else SendHost(Choice, Write);
    }

    internal static void PlayerDied()
    {
        if (!Active || !dead.Add(Self)) return;
        if (IsHost) Broadcast(Death, w => w.Write(Self));
        else SendHost(Death, w => w.Write(Self));
    }

    static void GameOver()
    {
        if (ending) return;
        ending = true;
        if (IsHost) Broadcast(EndRun, _ => { });
        if (GameManager.Instance) GameManager.Instance.OnDied();
    }

    static void TickPlayers()
    {
        if (IsHost && Room.Members.All(dead.Contains)) { GameOver(); return; }
        var player = MyPlayer.Instance;
        if (!player || !player.inited) return;
        if (Time.unscaledTime >= nextPosition)
        {
            nextPosition = Time.unscaledTime + .05f;
            var pose = new Pose(++serial, player.transform.position, player.transform.eulerAngles.y,
                (byte)Math.Clamp((int)(100 * player.inventory.playerHealth.GetHpRatio()), 0, 100));
            if (IsHost) Broadcast(Position, w => pose.Write(w, Self), false);
            else SendHost(Position, w => pose.Write(w, Self), false);
            foreach (var id in avatars.Keys.Where(id => !Room.Members.Contains(id)).ToArray())
            {
                if (avatars[id]) Object.Destroy(avatars[id].gameObject);
                avatars.Remove(id);
                targets.Remove(id);
            }
        }
        foreach (var (id, pose) in targets)
        {
            if (!avatars.TryGetValue(id, out var t) || !t)
            {
                var obj = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                obj.name = "Coop • " + Room.Name(id);
                obj.GetComponent<Collider>().enabled = false;
                obj.GetComponent<Renderer>().material.color = id == Host ? Color.yellow : Color.cyan;
                t = avatars[id] = obj.transform;
                t.position = pose.Position;
            }
            t.gameObject.SetActive(!dead.Contains(id));
            t.position = Vector3.Lerp(t.position, pose.Position, Time.unscaledDeltaTime * 18);
            t.rotation = Quaternion.Euler(0, pose.Yaw, 0);
        }
    }

    internal static void DrawPlayers()
    {
        if (!InStage || avatars.Count == 0) return;
        var camera = Camera.main;
        if (!camera) return;
        foreach (var (id, avatar) in avatars)
        {
            if (!avatar || dead.Contains(id)) continue;
            var p = camera.WorldToScreenPoint(avatar.position + Vector3.up * 1.6f);
            if (p.z <= 0) continue;
            string status = choices.Open(id) ? "Choosing" : $"{targets[id].Health}%";
            GUI.Box(new Rect(p.x - 88, Screen.height - p.y, 176, 23), $"{Room.Name(id)}  •  {status}");
        }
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
        if (IsHost ? id != peer : !Room.Members.Contains(id)) return;
        if (id == Self) return;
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
                if (dead.Add(id) && IsHost) Broadcast(Death, w => w.Write(id));
                break;
        }
    }
}
