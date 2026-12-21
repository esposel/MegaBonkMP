using Xunit;

namespace MegaBonkMP.Tests;

public sealed class ServerCatalogTests
{
    const ulong Lobby = 0x0184000000000001;

    [Fact]
    public void PublicListingKeepsOnlyCompatibleOpenGames()
    {
        string json = "{\"servers\":["
            + ServerCatalog.Announce(Lobby, "Hid\"DeN", 2, "1.0.0", 21750826, false) + ","
            + ServerCatalog.Announce(Lobby + 1, "Old", 1, "0.9.0", 21750826, false) + ","
            + ServerCatalog.Announce(9, "Bad", 1, "1.0.0", 21750826, false)
            + "]}";

        var rows = ServerCatalog.Parse(json, "1.0.0", 21750826);

        Assert.True(ServerCatalog.IsLobby(Lobby));
        var row = Assert.Single(rows);
        Assert.Equal("Hid\"DeN", row.Name);
        Assert.Equal(2, row.Players);
        Assert.True(row.Joinable);
    }

    [Fact]
    public void HandlesSteamNamesAndSkipsMalformedRowsWithoutHidingGoodLobbies()
    {
        var body = ServerCatalog.Announce(Lobby, "Hid}DeN", 1, "1.04", 21750826, true)
            .Replace("Hid}DeN", @"Hid}DeN \ud83d\udc80");
        var rows = ServerCatalog.Parse("{\"servers\": [null, {}, " + body + "]}", "1.04", 21750826);
        Assert.Equal("Hid}DeN 💀", Assert.Single(rows).Name);
    }

    [Fact]
    public void CatalogExcludesIncompatibleBuildsAndIncludesLaterPages()
    {
        var games = Enumerable.Range(0, 50).Select(i =>
            ServerCatalog.Announce(Lobby + (ulong)i, "Host", 1, "1.04", i == 0 ? 42 : 21750826, false));
        var rows = ServerCatalog.Parse("{\"servers\":[" + string.Join(",", games) + "]}", "1.04", 21750826);
        Assert.Equal(49, rows.Length);
        Assert.Equal(Lobby + 49, rows[^1].Lobby);
    }

    [Fact]
    public void RunningGameCanBeJoinedUntilItIsFull()
    {
        string open = ServerCatalog.Announce(Lobby, "Host", 1, "1.0.0", 21750826, true);
        var row = Assert.Single(ServerCatalog.Parse("{\"servers\":[" + open + "]}", "1.0.0", 21750826));
        Assert.True(row.Running);
        Assert.True(row.Joinable);

        string full = ServerCatalog.Announce(Lobby, "Host", 4, "1.0.0", 21750826, true);
        row = Assert.Single(ServerCatalog.Parse("{\"servers\":[" + full + "]}", "1.0.0", 21750826));
        Assert.False(row.Joinable);
    }
}
