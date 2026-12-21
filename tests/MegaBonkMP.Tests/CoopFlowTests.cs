using Assets.Scripts._Data.MapsAndStages;
using Assets.Scripts.Managers;
using Assets.Scripts.Utility;
using UnityEngine;
using Xunit;

namespace MegaBonkMP.Tests;

public sealed class CoopFlowTests : IDisposable
{
    public CoopFlowTests()
    {
        Isolation.Locked = false;
        MapController.InMenu = true;
        TransitionUI.Instance.isTransitioning = false;
        Time.unscaledTime = 0;
        Time.timeScale = 1;
        Coop.Connect();
    }

    public void Dispose()
    {
        Coop.Leave("Test complete");
        Coop.Shutdown();
    }

    static byte[] Packet(int stage, byte kind, params int[] values)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(Coop.Room.Round);
        writer.Write(stage);
        writer.Write(kind);
        foreach (int value in values) writer.Write(value);
        return stream.ToArray();
    }

    // The protocol bot joins over several frames: Selected, BeginMap,
    // StageReady, then Resume. Each reply is read on the bot's next tick.
    static void TickUntilBotVisible()
    {
        for (int i = 0; i < 6 && !Coop.BotVisible; i++) Coop.Tick();
        Assert.True(Coop.BotVisible);
    }

    static void EnterStage()
    {
        Coop.SceneStarted();
        Coop.Tick();
        Assert.True(Coop.InStage);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TeamDeathAllowsRematchInSameLobby(bool viaStart)
    {
        var room = Coop.Room;
        ulong lobby = room.LobbyId;
        new MapSelectionUi().StartMap();
        Coop.Tick();
        EnterStage();
        MapController.InMenu = false;
        byte[] oldReady = Packet(1, 3, 42);
        room.Deliver(2, oldReady);
        Coop.GameOver();
        Assert.True(Coop.Ending);
        Assert.Contains(room.Sent, p => p.Peer == 2 && p.Bytes[8] == 7);
        if (viaStart) Coop.RequestMenu();
        else TransitionUI.Instance.LoadMenu();
        Coop.Tick();
        Assert.True(MapController.InMenu && room.InLobby && Isolation.Locked);
        Assert.Equal(lobby, room.LobbyId);
        Assert.False(Coop.Active || Coop.InStage || Coop.Ending || room.Running);
        Assert.Equal(0, Coop.Seed);
        Assert.Equal("", Coop.Notice);
        if (viaStart)
        {
            Assert.True(room.StartRun());
            Coop.Tick();
        }
        var replay = new MapSelectionUi();
        replay.StartMap();
        Coop.Tick();
        EnterStage();
        Assert.Equal(1, replay.Starts);
        Assert.Equal(1, Coop.Stage);
        Assert.Equal(2u, room.Round);
        room.Sent.Clear();
        room.Deliver(2, oldReady);
        Coop.Broadcast(40, _ => { });
        Assert.Empty(room.Sent);
        room.Deliver(2, Packet(1, 3, 42));
        Assert.Contains(room.Sent, p => p.Peer == 2 && p.Bytes[8] == 4);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void HostReturnsTheTeamToTheLobbyAfterResults(bool teammate)
    {
        var room = Coop.Room;
        new MapSelectionUi().StartMap();
        Coop.Tick();
        EnterStage();
        if (teammate) room.Deliver(2, Packet(1, 3, 42));
        MapController.InMenu = false;
        Coop.GameOver();
        Assert.Equal(teammate ? 12 : 0, Coop.ReturnSeconds);
        Time.unscaledTime += 11;
        Coop.Tick();
        Assert.True(Coop.Ending);
        Time.unscaledTime += 1;
        Coop.Tick();
        Assert.Equal(teammate, MapController.InMenu);
        Assert.Equal(!teammate, Coop.Ending);
        Assert.True(room.InLobby);
    }

    [Fact]
    public void GuestLeavingMidRunStopsReceivingHostUpdates()
    {
        var room = Coop.Room;
        new MapSelectionUi().StartMap();
        Coop.Tick();
        EnterStage();
        room.Deliver(2, Packet(1, 3, 42));
        room.Deliver(3, Packet(1, 3, 42));
        room.Sent.Clear();
        room.Deliver(2, Packet(1, 15));
        Assert.All(room.Sent, p => Assert.Equal(3UL, p.Peer));
        room.Sent.Clear();
        Coop.Broadcast(40, _ => { });
        Assert.Equal(3UL, Assert.Single(room.Sent).Peer);
    }

    [Fact]
    public void AfterVictoryCanCloseAndCreateAgainWithoutEnablingSolo()
    {
        new MapSelectionUi().StartMap();
        Coop.Tick();
        EnterStage();
        Coop.NotifyFinish();
        Coop.ReturnToLobby();
        Coop.Leave("Left");
        Assert.False(Coop.Room.InLobby);
        var menu = new MapSelectionUi();
        menu.StartMap();
        Assert.Equal(0, menu.Starts);
        Coop.Room.InLobby = true;
        menu.StartMap();
        Coop.Tick();
        Assert.Equal(1, menu.Starts);
        Assert.True(Isolation.Locked);
    }

    [Fact]
    public void GuestReturningFirstWaitsForNewRoundAndIgnoresOldGameOver()
    {
        var room = Coop.Room;
        room.Self = 2;
        room.Observe("run:1");
        Coop.Tick();
        new MapSelectionUi().StartMap();
        room.Deliver(1, Packet(0, 2, 0, 1, 123));
        var end = Packet(1, 7);
        room.Deliver(1, end);
        Assert.True(Coop.Ending);
        Coop.ReturnToLobby();
        room.Observe("run:1");
        Coop.Tick();
        Assert.False(Coop.Active);
        var next = new MapSelectionUi();
        next.StartMap();
        room.Observe("ended:1");
        room.Observe("run:2");
        Coop.Tick();
        room.Deliver(1, end);
        room.Deliver(1, Packet(0, 2, 0, 1, 456));
        Assert.Equal(1, next.Starts);
        Assert.Equal(456, Coop.Seed);
        Assert.False(Coop.Ending);
    }

    [Theory]
    [InlineData("ended:1")]
    [InlineData("open:1")]
    [InlineData("run:2")]
    public void HostReturnsWhileGuestIsLoading(string phase)
    {
        var room = Coop.Room;
        room.Self = 2;
        room.Observe("run:1");
        Coop.Tick();
        new MapSelectionUi().StartMap();
        room.Deliver(1, Packet(0, 2, 0, 1, 123));
        MapController.InMenu = false;
        Coop.SceneStarted();
        Coop.Tick();
        Assert.Equal(0, Time.timeScale);
        TransitionUI.Instance.isTransitioning = true;
        room.Observe(phase);
        Coop.Tick();
        Assert.Equal(1, Time.timeScale);
        Assert.False(Coop.Active);
        TransitionUI.Instance.isTransitioning = false;
        Coop.Tick();
        Assert.True(MapController.InMenu && room.InLobby);
        room.Observe("run:2");
        room.Observe("open:1");
        room.Observe("ended:1");
        Coop.Tick();
        Assert.True(Coop.Active);
        Assert.Equal(2u, room.Round);
        Assert.Equal(0, Coop.Stage);
    }

    [Fact]
    public void GuestCanJoinAnotherLobbyAfterLeavingAndSeeResultsBeforeReturning()
    {
        new MapSelectionUi().StartMap();
        Coop.Tick();
        EnterStage();
        Coop.Leave("Left");
        var room = Coop.Room;
        room.Self = 2;
        room.InLobby = true;
        room.Observe("open:4");
        room.Observe("run:4");
        Assert.False(room.Running);
        room.Observe("run:5");
        Coop.Tick();
        Assert.True(Coop.Active && Isolation.Locked);
        new MapSelectionUi().StartMap();
        room.Deliver(1, Packet(0, 2, 0, 1, 123));
        Coop.SceneStarted();
        Coop.Tick();
        room.Deliver(1, Packet(1, 4, 0, 0));
        room.Observe("ended:5");
        Coop.Tick();
        Assert.True(Coop.InStage);
        room.Deliver(1, Packet(1, 7));
        Assert.True(Coop.Ending);
        room.Observe("open:5");
        Coop.Tick();
        Assert.True(room.InLobby);
        Assert.False(Coop.Active || Coop.Ending);
    }

    [Fact]
    public void LocalBotCanEnterMidRunWithoutChangingSteamOccupancy()
    {
        Coop.Room.Members = [1];
        new MapSelectionUi().StartMap();
        Coop.Tick();
        EnterStage();
        Assert.False(Coop.BotOnline);
        Coop.Tick(toggleBot: true);
        Assert.True(Coop.BotOnline);
        TickUntilBotVisible();
        Assert.Equal(1, SteamLoopback.Pair.Open);
        Assert.Equal(1, Coop.Room.Occupied);
        Assert.Empty(Coop.Room.Sent);
        Coop.Tick(toggleBot: true);
        Assert.False(Coop.BotOnline || Coop.BotVisible);
        Assert.Equal(0, SteamLoopback.Pair.Open);
        Assert.True(Coop.InStage);
    }

    [Fact]
    public void BotFollowsHostBetweenStagesAndGivesWayToRealPlayers()
    {
        Coop.Room.Members = [1];
        Coop.Tick(toggleBot: true);
        Assert.True(Coop.BotOnline);
        Assert.False(Coop.BotVisible);
        new MapSelectionUi().StartMap();
        Coop.Tick();
        EnterStage();
        TickUntilBotVisible();
        Assert.True(Coop.NextStage(false));
        Assert.False(Coop.BotVisible);
        EnterStage();
        TickUntilBotVisible();
        Coop.Room.Members = [1, 2, 3, 4];
        Coop.Tick();
        Assert.False(Coop.BotOnline || Coop.BotVisible);
        Assert.Equal(0, SteamLoopback.Pair.Open);
    }

    [Fact]
    public void LocalBotOnlyWorksInANonFullHostedLobby()
    {
        Coop.Tick(toggleBot: true);
        Assert.False(Coop.BotOnline);
        Coop.Room.Members = [1, 2];
        Coop.Room.Self = 2;
        Coop.Tick(toggleBot: true);
        Assert.False(Coop.BotOnline);
        Coop.Room.Self = 1;
        Coop.Tick(toggleBot: true);
        Assert.True(Coop.BotOnline);
        Coop.Room.Leave();
        Coop.Tick();
        Assert.False(Coop.BotOnline);
        Assert.Equal(0, SteamLoopback.Pair.Open);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void HostDoesNotWaitForUnconfirmedPlayers(bool alone, bool clickStartFirst)
    {
        if (alone) Coop.Room.Members = [1];
        if (clickStartFirst)
        {
            Assert.True(Coop.Room.StartRun());
            Coop.Tick();
        }
        var menu = new MapSelectionUi();
        menu.StartMap();
        menu.StartMap();
        Coop.Tick();
        Assert.Equal(1, menu.Starts);
        EnterStage();
        Assert.Equal(1, Time.timeScale);
        Assert.Empty(Coop.Room.Sent);
    }

    [Fact]
    public void LateGuestFollowsHostPortalsAndGetsOneSnapshot()
    {
        var host = Coop.Room;
        new MapSelectionUi { mapData = new(EMap.Desert), mapTierIndex = 2 }.StartMap();
        Coop.Tick();
        int first = Coop.Seed;
        EnterStage();
        Assert.True(Coop.NextStage(false));
        int second = Coop.Seed;
        EnterStage();
        Assert.True(Coop.NextStage(true));
        int final = Coop.Seed;
        host.Deliver(2, Packet(0, 1));
        host.Deliver(2, Packet(1, 3, 42));
        host.Deliver(2, Packet(2, 3, 42));
        host.Deliver(2, Packet(3, 3, 42));
        Assert.Equal(3, host.Sent.Count); // Host is still loading, no early resume.
        EnterStage();
        MyTime.runTimer = 300;
        MyTime.stageTimer = 20;
        host.Deliver(2, Packet(3, 3, 42));
        host.Deliver(2, Packet(3, 3, 42));
        Assert.All(host.Sent, entry => Assert.Equal(2UL, entry.Peer));
        // A repeated StageReady gets Resume again (a guest that lost contact
        // rejoins), but the chest manifest snapshot (23) is still sent once.
        Assert.Equal(new byte[] { 2, 5, 5, 4, 23, 4 }, host.Sent.Select(p => p.Bytes[8]));
        Assert.Equal(0, host.Sent[1].Bytes[9]);
        Assert.Equal(1, host.Sent[2].Bytes[9]);

        // Drive the actual guest handlers with the host's encoded messages.
        Coop.Leave("Switch test endpoint");
        Coop.Shutdown();
        Isolation.Locked = false;
        Coop.Connect();
        var guest = Coop.Room;
        guest.Self = 2;
        guest.Observe("run:1");
        guest.Connected = false;
        Coop.Tick();
        var menu = new MapSelectionUi();
        menu.StartMap();
        Coop.Tick();
        Assert.Empty(guest.Sent);
        guest.Connected = true;
        Coop.Tick();
        Assert.Equal(Packet(0, 1), Assert.Single(guest.Sent).Bytes);
        guest.Deliver(1, host.Sent[0].Bytes);
        Assert.Equal(1, menu.Starts);
        Assert.Equal(EMap.Desert, menu.mapData.eMap);
        Assert.Equal(2, menu.mapTierIndex);
        Assert.Equal(first, Coop.Seed);
        Coop.SceneStarted();
        Coop.Tick();
        Assert.False(Coop.InStage);
        guest.Deliver(1, host.Sent[1].Bytes);
        Assert.Equal(second, Coop.Seed);
        Coop.Tick();
        guest.Deliver(1, host.Sent[2].Bytes);
        Assert.Equal(final, Coop.Seed);
        Coop.Tick();
        Assert.Equal(3, Coop.Stage);
        Assert.Equal(0, Time.timeScale);
        MyTime.stageTimer = MyTime.runTimer = 0;
        guest.Deliver(1, host.Sent[3].Bytes);
        Assert.True(Coop.InStage);
        Assert.Equal(1, Time.timeScale);
        Assert.Equal(300, MyTime.runTimer);
        Assert.Equal(20, MyTime.stageTimer);
    }

    [Fact]
    public void BadMapDoesNotEndHostSessionOrReceiveGameplay()
    {
        new MapSelectionUi().StartMap();
        Coop.Tick();
        EnterStage();
        Coop.Room.Deliver(2, Packet(1, 3, 999));
        Coop.Room.Deliver(3, Packet(1, 3, 42));
        Coop.Tick();
        Coop.Broadcast(40, _ => { });
        Assert.True(Coop.InStage);
        Assert.Equal(9, Assert.Single(Coop.Room.Sent, p => p.Peer == 2).Bytes[8]);
        Assert.Equal(3UL, Assert.Single(Coop.Room.Sent, p => p.Bytes[8] == 40).Peer);
    }

    [Fact]
    public void EarlyConfirmationRetriesWithoutASecondClickAndReleasesClockOnLeave()
    {
        Coop.Room.Self = 2;
        var menu = new MapSelectionUi();
        menu.StartMap();
        Assert.False(Coop.Active);
        Coop.Room.Observe("run:1");
        Coop.Tick();
        Coop.Tick();
        Time.unscaledTime += 2;
        Coop.Tick();
        Assert.Equal(2, Coop.Room.Sent.Count);
        Coop.Room.Deliver(1, Packet(0, 2, 0, 1, 123));
        Coop.Room.Deliver(1, Packet(0, 2, 0, 1, 123));
        Assert.Equal(1, menu.Starts);
        Coop.SceneStarted();
        Coop.Tick();
        Assert.Equal(0, Time.timeScale);
        Coop.Room.Deliver(1, Packet(1, 9));
        Coop.Tick();
        Assert.False(Coop.Active);
        Assert.Equal(1, Time.timeScale);
        Assert.False(Application.runInBackground);
    }

    [Fact]
    public void PublicLobbyKeepsRunningInBackgroundUntilClosed()
    {
        Coop.Tick();
        Assert.True(Application.runInBackground);
        Assert.False(Coop.Active);
        Coop.Room.Leave();
        Coop.Tick();
        Assert.False(Application.runInBackground);
    }

    [Fact]
    public void SoloChallengesRemainAvailableOutsideMultiplayer()
    {
        var menu = new MapSelectionUi { challenge = new object() };
        Assert.False(Coop.Select(menu));
        Assert.False(Coop.Room.Running);
        Coop.Room.Leave();
        Assert.True(Coop.Select(menu));
        Isolation.Locked = true;
        Assert.False(Coop.Select(menu));
    }
}
