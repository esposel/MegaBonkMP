namespace MegaBonkMP;

// The host records native stage transitions. A newcomer follows the same path
// (including the final portal) without releasing the clock on skipped stages.
internal sealed class RunSync
{
    internal enum Reply { Wait, Advance, Resume, Mismatch, AlreadyPlaying }
    internal readonly record struct Transition(bool Final, int Seed);

    readonly List<Transition> path = new();
    readonly HashSet<ulong> playing = new();
    uint? fingerprint;

    internal int Stage => path.Count;
    internal int FirstSeed => path[0].Seed;
    public HashSet<ulong>.Enumerator GetEnumerator() => playing.GetEnumerator();
    internal bool Playing(ulong id) => playing.Contains(id);
    internal void Remove(ulong id) => playing.Remove(id);

    internal void Reset()
    {
        path.Clear();
        playing.Clear();
        fingerprint = null;
    }

    internal void Load(int seed, bool final)
    {
        path.Add(new Transition(final, seed));
        playing.Clear();
        fingerprint = null;
    }

    internal void Open(uint signature) => fingerprint = signature;

    internal Reply Ready(ulong peer, int stage, uint signature, out Transition next)
    {
        next = default;
        if (stage < 1 || stage > Stage) return Reply.Wait;
        if (playing.Contains(peer)) return Reply.AlreadyPlaying;
        if (stage < Stage)
        {
            next = path[stage];
            return Reply.Advance;
        }
        if (!fingerprint.HasValue) return Reply.Wait;
        return fingerprint == signature ? Reply.Resume : Reply.Mismatch;
    }

    // Only admit the peer once its reliable resume packet has been queued.
    internal void Admit(ulong peer) => playing.Add(peer);
}
