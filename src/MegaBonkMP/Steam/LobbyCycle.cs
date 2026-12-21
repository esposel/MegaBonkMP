namespace MegaBonkMP;

// Steam can coalesce the "open" update between two runs. A guest returning
// early must ignore the previous run, but still notice the next one.
internal sealed class LobbyCycle
{
    internal uint Round { get; private set; }
    internal bool Running { get; private set; }
    internal string OpenPhase => $"open:{Round}";
    internal string EndPhase => $"ended:{Round}";
    internal string NextPhase => $"run:{Round + 1}";

    internal static bool IsOpen(string phase, out uint id)
    {
        id = 0;
        return phase.StartsWith("open:", StringComparison.Ordinal)
            && uint.TryParse(phase.AsSpan(5), out id);
    }

    internal static bool IsRun(string phase, out uint id)
    {
        id = 0;
        return phase.StartsWith("run:", StringComparison.Ordinal)
            && uint.TryParse(phase.AsSpan(4), out id) && id != 0;
    }

    internal bool Observe(string phase, bool linked, bool inStage = false)
    {
        // A guest still loading isn't in the host's EndRun broadcast.
        // In-stage guests receive that packet and see the native results.
        if (!inStage && phase == EndPhase)
        {
            Running = false;
            return false;
        }
        if (IsOpen(phase, out uint completed) && completed >= Round)
        {
            Round = completed;
            Running = false;
            return false;
        }
        if (!IsRun(phase, out uint id) || id <= Round || !linked) return false;
        Round = id;
        Running = true;
        return true;
    }

    internal void Return() => Running = false;

    internal void Clear()
    {
        Round = 0;
        Running = false;
    }
}
