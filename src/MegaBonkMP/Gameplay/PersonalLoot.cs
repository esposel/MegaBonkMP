namespace MegaBonkMP;

// One ledger per stage. Gold, price increases, luck, magnetism and inventory
// remain native to each player's process; only spawn events cross the wire.
internal sealed class PersonalLoot
{
    readonly HashSet<(ulong Player, uint Chest)> opened = new();
    readonly HashSet<(ulong Player, uint Drop)> received = new();

    internal bool Reserve(ulong player, uint chest, bool canAfford) =>
        canAfford && chest != 0 && opened.Add((player, chest));

    internal void Cancel(ulong player, uint chest) => opened.Remove((player, chest));

    internal bool Receive(ulong player, uint drop) => drop != 0 && received.Add((player, drop));
}

internal sealed class ChoiceTimer
{
    internal const float Duration = 15;
    readonly Dictionary<ulong, float> deadlines = new();

    internal void Set(ulong player, bool open, float now)
    {
        if (open) deadlines.TryAdd(player, now + Duration);
        else deadlines.Remove(player);
    }

    internal bool Open(ulong player) => deadlines.ContainsKey(player);
    internal float Remaining(ulong player, float now) =>
        deadlines.TryGetValue(player, out var deadline) ? Math.Max(0, deadline - now) : 0;
    internal void Clear() => deadlines.Clear();
}
