using UnityEngine;

namespace MegaBonkMP;

internal static partial class Coop
{
    // World-space offset from the player, not an absolute camera position.
    // This keeps the view attached to the interpolated avatar between packets.
    readonly record struct View(Vector3 Offset, Vector3 Angles, float Fov)
    {
        internal bool Valid => Offset.sqrMagnitude is > .01f and < 2500f &&
            Angles.x is >= -360 and <= 360 && Angles.y is >= -360 and <= 360 &&
            Angles.z is >= -360 and <= 360 && Fov is >= 15 and <= 140;

        internal static View Capture(Vector3 player)
        {
            var cam = GameplayCamera();
            if (!cam) return default;
            var view = new View(cam!.transform.position - player, cam.transform.eulerAngles, cam.fieldOfView);
            return view.Valid ? view : default;
        }

        internal void Write(BinaryWriter w)
        {
            w.Write(Offset.x); w.Write(Offset.y); w.Write(Offset.z);
            w.Write(Angles.x); w.Write(Angles.y); w.Write(Angles.z);
            w.Write(Fov);
        }

        internal static View Read(BinaryReader r)
        {
            var view = new View(new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle()),
                new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle()), r.ReadSingle());
            return view.Valid ? view : default;
        }
    }

    static Camera? GameplayCamera()
    {
        var controller = PlayerCamera.Instance;
        var cam = controller ? controller.camera : null;
        return cam && cam!.isActiveAndEnabled ? cam : Camera.main;
    }

    static Camera? spectatorCamera;
    static Vector3 savedPosition, offset;
    static Quaternion savedRotation, rotation;
    static float savedFov, fov;
    internal static ulong Watching { get; private set; }
    internal static string WatchingName { get; private set; } = "";
    internal static int WatchingHealth => targets.TryGetValue(Watching, out var pose) ? pose.Health : 0;

    static ulong SelectTeammate(int direction)
    {
        // The Steam roster is sorted. Only a recent gameplay packet qualifies
        // a member: never select a bot, a player in the lobby or a stale avatar.
        ulong first = 0, last = 0, before = 0, after = 0;
        bool found = false;
        float cutoff = Time.unscaledTime - 2;
        foreach (ulong id in Room.Members)
        {
            if (id == Self || dead.Contains(id) || (IsHost && !run.Playing(id)) ||
                !targets.TryGetValue(id, out var pose) || pose.Arrived < cutoff ||
                !avatars.TryGetValue(id, out var avatar) || !avatar) continue;
            if (first == 0) first = id;
            last = id;
            if (id == Watching) found = true;
            if (id < Watching) before = id;
            if (id > Watching && after == 0) after = id;
        }
        if (direction == 0 && found) return Watching;
        if (direction < 0) return before != 0 ? before : last;
        return after != 0 ? after : first;
    }

    // PlayerCamera updates in Update. Apply the spectator view afterwards,
    // without moving the host character or changing the simulation's target.
    internal static void Spectate(int direction)
    {
        ulong id = InStage && Dead && !ending ? SelectTeammate(direction) : 0;
        if (id == 0) { StopSpectating(); return; }
        var cam = GameplayCamera();
        if (!cam || cam != spectatorCamera) StopSpectating();
        if (!cam) return;
        var tr = cam!.transform;
        if (!spectatorCamera)
        {
            spectatorCamera = cam;
            savedPosition = tr.localPosition;
            savedRotation = tr.localRotation;
            savedFov = cam.fieldOfView;
        }
        bool changed = Watching != id;
        if (changed)
        {
            Watching = id;
            WatchingName = Room.Name(id);
        }
        var pose = targets[id];
        var view = pose.CameraView;
        if (!view.Valid)
        {
            var behind = Quaternion.Euler(0, pose.Yaw, 0) * new Vector3(0, 3, -6);
            view = new View(behind, new Vector3(18, pose.Yaw, 0), savedFov);
        }
        float blend = changed ? 1 : 1 - MathF.Exp(-20 * Time.unscaledDeltaTime);
        offset = Vector3.Lerp(offset, view.Offset, blend);
        var aim = Quaternion.Euler(view.Angles.x, view.Angles.y, view.Angles.z);
        rotation = changed ? aim : Quaternion.Slerp(rotation, aim, blend);
        fov = changed ? view.Fov : Mathf.Lerp(fov, view.Fov, blend);
        tr.SetPositionAndRotation(avatars[id].position + offset, rotation);
        cam.fieldOfView = fov;
    }

    internal static void StopSpectating()
    {
        var cam = spectatorCamera;
        spectatorCamera = null;
        Watching = 0;
        WatchingName = "";
        if (!cam) return;
        cam!.transform.localPosition = savedPosition;
        cam.transform.localRotation = savedRotation;
        cam.fieldOfView = savedFov;
    }
}
