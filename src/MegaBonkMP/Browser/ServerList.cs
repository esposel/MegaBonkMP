using System.Net.Http;

namespace MegaBonkMP;

internal static class ServerList
{
    internal const string Endpoint = "https://farmar.online/megabonk";
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(4) };
    static volatile ServerCatalog.Entry[] current = Array.Empty<ServerCatalog.Entry>();
    static int busy, lastPing;
    static Task pending = Task.CompletedTask;
    static (ulong Lobby, int Players, bool Running) previous;
    static long nextPulse;

    internal static IReadOnlyList<ServerCatalog.Entry> Current => current;
    internal static string Notice { get; private set; } = "Looking for open games...";

    internal static void Refresh(int build)
    {
        if (build <= 0 || Interlocked.Exchange(ref busy, 1) == 1) return;
        _ = Task.Run(async () =>
        {
            try
            {
                string json = await Http.GetStringAsync(Endpoint + "/list");
                var rows = ServerCatalog.Parse(json, Plugin.ModVersion, build);
                current = rows;
                Notice = rows.Length == 0 ? "No open games." : "";
            }
            catch (Exception)
            {
                current = Array.Empty<ServerCatalog.Entry>();
                Notice = "Server list unavailable.";
            }
            finally { Interlocked.Exchange(ref busy, 0); }
        });
    }

    internal static void Pulse(ulong lobby, SteamRoom room)
    {
        long now = Environment.TickCount64;
        var game = (lobby, room.Occupied, room.Running);
        if (!pending.IsCompleted || (previous == game && now < nextPulse)) return;
        previous = game;
        nextPulse = now + 8000;
        string body = ServerCatalog.Announce(lobby, room.Name(room.Self), room.Occupied,
            Plugin.ModVersion, room.Build, room.Running, room.Self, lastPing);
        pending = Send("/announce", body);
    }

    internal static void Withdraw(ulong lobby)
    {
        if (!ServerCatalog.IsLobby(lobby)) return;
        previous = default;
        pending = WithdrawAfter(pending, lobby);
    }

    static async Task WithdrawAfter(Task announcement, ulong lobby)
    {
        // A slower heartbeat must not republish a closed room after /leave.
        await announcement.ConfigureAwait(false);
        lastPing = 0;
        await Send("/leave", $"{{\"lobby\":\"{lobby}\"}}").ConfigureAwait(false);
    }

    static async Task Send(string path, string body)
    {
        var started = Environment.TickCount64;
        try
        {
            using var content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");
            using var response = await Http.PostAsync(Endpoint + path, content).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            if (path == "/announce")
                lastPing = (int)Math.Clamp(Environment.TickCount64 - started, 1, 9999);
        }
        catch (Exception ex)
        {
            Coop.Log($"Server list {path} failed: {ex.Message}");
        }
    }
}
