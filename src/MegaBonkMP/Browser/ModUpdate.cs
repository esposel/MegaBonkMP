using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;

namespace MegaBonkMP;

// Downloads a newer plugin beside the loaded DLL. Windows keeps the running
// copy mapped, so the replacement is used the next time MegaBonk starts.
internal static class ModUpdate
{
    const int MaxBytes = 2_000_000;
    internal static string Notice { get; private set; } = "";

    internal static void Watch(string dllPath, string local, Action<string> log)
    {
        _ = Task.Run(async () =>
        {
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
                using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false });
                string json = await http.GetStringAsync(ServerList.Endpoint + "/version", timeout.Token);
                if (!ModRelease.TryRead(json, out string version, out string sha) || !ModRelease.Newer(local, version)) return;
                byte[] bytes = await Download(http, ServerList.Endpoint + "/MegaBonkMP.dll", timeout.Token);
                string got = Convert.ToHexString(SHA256.HashData(bytes));
                if (!got.Equals(sha, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Update hash mismatch.");
                Install(dllPath, bytes, new Version(version));
                Notice = $"v{version} ready. Restart MegaBonk.";
                log(Notice);
            }
            catch (Exception ex) { log("Update check failed: " + ex.Message); }
        });
    }

    static async Task<byte[]> Download(HttpClient http, string url, CancellationToken token)
    {
        using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token);
        response.EnsureSuccessStatusCode();
        long length = response.Content.Headers.ContentLength ?? 0;
        if (length < 1 || length > MaxBytes) throw new InvalidDataException("Invalid update size.");
        var bytes = new byte[length];
        using var stream = await response.Content.ReadAsStreamAsync(token);
        int got = 0;
        while (got < bytes.Length)
        {
            int read = await stream.ReadAsync(bytes.AsMemory(got), token);
            if (read == 0) throw new EndOfStreamException();
            got += read;
        }
        return bytes;
    }

    static void Install(string dllPath, byte[] bytes, Version release)
    {
        // Never apply an orphaned .new/.sha256 pair from an older installation.
        string incoming = dllPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(incoming, bytes);
            var candidate = AssemblyName.GetAssemblyName(incoming);
            var expected = new Version(release.Major, release.Minor, Math.Max(0, release.Build), Math.Max(0, release.Revision));
            if (candidate.Name != "MegaBonkMP" || candidate.Version != expected ||
                AssemblyName.GetAssemblyName(dllPath).Version >= expected)
                throw new InvalidDataException("Unexpected plugin name or version.");
            File.Replace(incoming, dllPath, dllPath + ".old");
        }
        finally { File.Delete(incoming); }
    }
}
