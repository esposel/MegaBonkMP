using System.Text;
using System.Text.Json;

namespace MegaBonkMP;

// Pure listing rules. The Linux directory stores the same JSON shape.
internal static class ServerCatalog
{
    internal readonly record struct Entry(ulong Lobby, string Name, int Players, int Max, string Version, int Build, bool Running)
    {
        internal bool Joinable => Players < Max;
    }

    internal static bool IsLobby(ulong id) => (id >> 56) != 0 && ((id >> 52) & 15) == 8
        && (id & (1UL << 50)) != 0 && (uint)id != 0;

    internal static string Announce(ulong lobby, string name, int players, string version, int build, bool running, ulong host = 0, int ping = 0) =>
        "{"
        + $"\"lobby\":\"{lobby}\","
        + $"\"name\":\"{Escape(name)}\","
        + $"\"players\":{Math.Clamp(players, 1, 4)},"
        + "\"max\":4,"
        + $"\"version\":\"{Escape(version)}\","
        + $"\"build\":{build},"
        + $"\"phase\":\"{(running ? "run" : "lobby")}\","
        + $"\"host\":\"{host}\","
        + $"\"ping\":{Math.Clamp(ping, 0, 9999)}"
        + "}";

    internal static Entry[] Parse(string json, string version, int build)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("servers", out var rows)
            || rows.ValueKind != JsonValueKind.Array) throw new InvalidDataException("Invalid server list.");
        var found = new List<Entry>();
        foreach (var item in rows.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object ||
                !ulong.TryParse(Field(item, "lobby"), out ulong lobby) || !IsLobby(lobby)) continue;
            if (Field(item, "version") != version || Number(item, "build") != build) continue;
            int players = Number(item, "players");
            string phase = Field(item, "phase");
            if (players is < 1 or > 4 || phase is not ("run" or "lobby")) continue;
            string name = Field(item, "name").Trim();
            if (name.Length == 0) continue;
            found.Add(new Entry(lobby, name, players, 4, version, build, phase == "run"));
            if (found.Count == 100) break;
        }
        return found.ToArray();
    }

    static string Field(JsonElement item, string key) =>
        item.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? "" : "";

    static int Number(JsonElement item, string key) =>
        item.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.Number
            && value.TryGetInt32(out int number) ? number : 0;

    internal static string Escape(string value)
    {
        var clean = new StringBuilder(Math.Min(32, value.Length));
        int visible = 0;
        foreach (char c in value)
        {
            if (visible == 32) break;
            if (c < ' ') continue;
            if (c is '"' or '\\') clean.Append('\\');
            clean.Append(c);
            visible++;
        }
        return clean.ToString();
    }
}
