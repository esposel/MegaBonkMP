namespace MegaBonkMP;

// The host's memory of who may stay. A kick ends when that player leaves the
// lobby, so they can join again. A ban lasts until this lobby closes.
internal sealed class HostRules
{
    readonly HashSet<ulong> banned = new();
    readonly HashSet<ulong> kicked = new();

    internal bool Moderate(ulong self, ulong id, bool ban)
    {
        if (id == 0 || id == self) return false;
        if (ban) banned.Add(id);
        else kicked.Add(id);
        return true;
    }

    internal bool Blocks(ulong id) => banned.Contains(id) || kicked.Contains(id);

    internal void ReleaseKicks(IEnumerable<ulong> present)
    {
        var here = present as ISet<ulong> ?? present.ToHashSet();
        kicked.RemoveWhere(id => !here.Contains(id));
    }

    internal string Publish()
    {
        var tokens = banned.Select(id => "b:" + id).Concat(kicked.Select(id => "k:" + id));
        string text = string.Join(",", tokens);
        return text.Length == 0 ? "0" : text;
    }

    internal static int Against(string data, ulong id)
    {
        if (id == 0 || data.Length == 0) return 0;
        foreach (string token in data.Split(','))
        {
            if (token.Length < 3 || token[1] != ':') continue;
            if (token.AsSpan(2).SequenceEqual(id.ToString()))
                return token[0] == 'b' ? 2 : token[0] == 'k' ? 1 : 0;
        }
        return 0;
    }

    internal void Clear()
    {
        banned.Clear();
        kicked.Clear();
    }
}
