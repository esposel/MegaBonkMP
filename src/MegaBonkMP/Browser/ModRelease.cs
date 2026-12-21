using System.Text.Json;

namespace MegaBonkMP;

// Decides whether the published farmar.online build should replace this one.
internal static class ModRelease
{
    internal static bool Newer(string local, string remote) =>
        Version.TryParse(local, out var mine) && Version.TryParse(remote, out var theirs) && theirs > mine;

    internal static bool TryRead(string json, out string version, out string sha256)
    {
        version = sha256 = "";
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("version", out var tag) || tag.ValueKind != JsonValueKind.String ||
                !root.TryGetProperty("sha256", out var hash) || hash.ValueKind != JsonValueKind.String)
                return false;
            version = tag.GetString()!;
            sha256 = hash.GetString()!;
            return Version.TryParse(version, out _) && sha256.Length == 64 && sha256.All(Uri.IsHexDigit);
        }
        catch (JsonException) { return false; }
    }
}
