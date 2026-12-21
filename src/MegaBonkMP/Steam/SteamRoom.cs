#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Assets.Scripts.Managers;
using static MegaBonkMP.SteamNative;

namespace MegaBonkMP;

// All public operations, including Dispose and Packet delivery, run on the main thread.
internal sealed class SteamRoom : IDisposable
{
    private const int Capacity = 4;
    private const string InviteHint = "Or accept a Steam invite.";
    private const string Protocol = "MegaBonkMP/3:" + Plugin.ModVersion;
    private const string VersionKey = "mbmp.version", PhaseKey = "mbmp.phase", ReadyKey = "mbmp.ready", OutKey = "mbmp.out";
    private readonly Action<string> log;
    private readonly HashSet<ulong> ready = new();
    private readonly HostRules rules = new();
    private readonly LobbyCycle cycle = new();
    private SteamChannel? steam;
    private SteamLinks? links;
    private ulong lobby, pending, target;
    private long retryAt, deadline, nextRefresh, nextLog;
    private long connectUntil;
    private bool disposed, launchChecked, cancelled, localReady, wantPublic;
    private ulong[] members = Array.Empty<ulong>();
    private string version = "", published = "", posted = "";
    internal string? Ejected;
    // Whether this player can become the run's host if Steam hands it the lobby.
    internal Func<bool>? CanTakeOver;
    // A lobby we could not leave while Steam was offline. Leave it once back
    // online so Steam passes ownership to a guest who can continue the run.
    private ulong orphan;

    public SteamRoom(Action<string> log) => this.log = log ?? throw new ArgumentNullException(nameof(log));
    public event Action<ulong, byte[]>? Packet;
    public ulong Self => steam?.Self ?? 0;
    public ulong Host { get; private set; }
    public ulong LobbyId => lobby;
    public bool InLobby => lobby != 0;
    public bool IsHost => InLobby && Host == Self;
    public bool Running => cycle.Running;
    public uint Round => cycle.Round;
    public bool Listed { get; private set; }
    public int Build => steam?.Build ?? 0;
    public int Occupied { get; private set; }
    public string Status { get; private set; } = "Waiting for Steam...";
    public IEnumerable<ulong> Members => members;
    private IntPtr MM => steam!.Matchmaking;

    public string Name(ulong id)
    {
        if (steam == null || !steam.Current || id == 0) return id.ToString();
        string? name = Marshal.PtrToStringUTF8(SteamAPI_ISteamFriends_GetFriendPersonaName(steam.Friends, id));
        return string.IsNullOrWhiteSpace(name) ? id.ToString() : name;
    }

    public bool IsReady(ulong id) => ready.Contains(id);
    public bool Linked(ulong id) => id == Self || links?.Verified(id) == true;

    public void Tick()
    {
        if (disposed || Environment.TickCount64 < retryAt) return;
        try
        {
            if (steam == null)
            {
                steam = new SteamChannel();
                log($"Connected to Steam. Build {steam.Build}.");
                Status = InviteHint;
                if (!launchChecked)
                {
                    launchChecked = true;
                    ulong requested = SteamChannel.LaunchLobby();
                    if (requested != 0) Begin(requested);
                }
            }
            if (!steam.Online) throw new InvalidOperationException("Disconnected from Steam.");
            if (orphan != 0)
            {
                if (orphan != lobby) SteamAPI_ISteamMatchmaking_LeaveLobby(MM, orphan);
                orphan = 0;
            }
            if (steam.Pump(pending, target, out ulong invite, out ulong entered, out string? error))
            {
                pending = 0;
                if (cancelled)
                {
                    if (error == null) SteamAPI_ISteamMatchmaking_LeaveLobby(MM, entered);
                    Notice("Request canceled.");
                }
                else if (error != null) Notice(error);
                else Enter(entered, target == 0);
            }
            if (pending != 0 && Environment.TickCount64 >= deadline)
                throw new InvalidOperationException("Steam lobby request timed out.");
            if (invite != 0 && invite != lobby && pending == 0 && !Running
                && (InLobby || MapController.IsMainMenu()))
            {
                if (InLobby) Leave();
                Begin(invite);
            }
            if (!InLobby) return;
            if (steam.LobbyChanged || Environment.TickCount64 >= nextRefresh) Refresh();
            if (links == null) return;
            links.Tick(Deliver);
            if (links == null) return;
            if (!IsHost)
            {
                // During a run, Coop decides when a silent host is gone; Steam may
                // still hand the lobby to another guest within this window.
                if (links.Verified(Host)) connectUntil = 0;
                else if (connectUntil == 0) connectUntil = Environment.TickCount64 + (Running ? 60000 : 30000);
                else if (Environment.TickCount64 >= connectUntil)
                    End(Running ? "Lost connection to the host." : "Host connection timed out.");
            }
            if (Listed && IsHost) ServerList.Pulse(lobby, this);
        }
        catch (Exception ex) when (ex is InvalidOperationException or DllNotFoundException
            or EntryPointNotFoundException or BadImageFormatException)
        {
            Disconnect();
            retryAt = Environment.TickCount64 + 3000;
            Notice(ex.Message);
        }
    }

    public void Create(bool open = true)
    {
        if (disposed || InLobby || pending != 0) return;
        if (steam == null || !steam.Online) { Notice("Waiting for Steam..."); return; }
        wantPublic = open;
        Begin(0);
    }

    public void Join(ulong id)
    {
        if (disposed || InLobby || pending != 0 || !ServerCatalog.IsLobby(id)) return;
        if (steam == null || !steam.Online) { Notice("Waiting for Steam..."); return; }
        Begin(id);
    }

    private void Begin(ulong id)
    {
        cancelled = false;
        target = id;
        deadline = Environment.TickCount64 + 30000;
        bool open = id == 0 && wantPublic;
        pending = id == 0
            ? SteamAPI_ISteamMatchmaking_CreateLobby(MM, open ? 2 : 0, Capacity) // 2 = public, 0 = invite only
            : SteamAPI_ISteamMatchmaking_JoinLobby(MM, id);
        Notice(pending == 0 ? "Steam rejected the request."
            : id != 0 ? "Joining lobby..."
            : open ? "Creating public game..." : "Creating private lobby...");
    }

    private void Enter(ulong id, bool created)
    {
        lobby = id;
        Host = SteamAPI_ISteamMatchmaking_GetLobbyOwner(MM, lobby);
        if (Host == 0 || created != IsHost) { End("Lobby host unavailable."); return; }
        // The suffix names the lobby's first host and survives host migration.
        string expected = $"{Protocol}:{steam!.Build}:";
        version = created ? expected + Host : Data(VersionKey);
        if (created)
        {
            if (!SetData(VersionKey, version) || !SetData(PhaseKey, cycle.OpenPhase))
            {
                End("Could not set up the lobby.");
                return;
            }
        }
        else
        {
            string phase = Data(PhaseKey);
            if (!version.StartsWith(expected, StringComparison.Ordinal) || version.Length == expected.Length)
            {
                End("Game or mod versions don't match.");
                return;
            }
            if (!LobbyCycle.IsOpen(phase, out _) && !LobbyCycle.IsRun(phase, out _))
            {
                End("Run ended. Try again when the lobby reopens.");
                return;
            }
        }
        Listed = created && wantPublic;
        connectUntil = Environment.TickCount64 + 30000;
        links = new SteamLinks(steam, lobby, Encoding.ASCII.GetBytes($"{version}:{lobby}"));
        SetMember(VersionKey, version);
        Refresh();
    }

    public void Moderate(ulong id, bool ban)
    {
        if (!IsHost || !rules.Moderate(Self, id, ban)) return;
        SyncModeration();
        Coop.NotifyRemoval(id, ban);
        links?.Drop(id);
    }

    private void SyncModeration()
    {
        if (!IsHost || !steam!.Current) return;
        string next = rules.Publish();
        if (next == posted) return;
        if (SetData(OutKey, next)) posted = next;
    }

    public void Invite()
    {
        if (IsHost && Occupied < Capacity && steam!.Current)
            SteamAPI_ISteamFriends_ActivateGameOverlayInviteDialog(steam.Friends, lobby);
    }

    public void Ready(bool ready)
    {
        if (!InLobby || Running || !steam!.Current) return;
        localReady = ready;
        Refresh();
    }

    public bool StartRun()
    {
        if (!IsHost || Running || !steam!.Current) return false;
        Refresh();
        if (!IsHost || members.Length < 1) return false;
        // Leave the lobby joinable. Players can still enter after the run starts.
        string phase = cycle.NextPhase;
        if (!SetData(PhaseKey, phase))
        {
            Notice("Could not start the run. Try again.");
            return false;
        }
        cycle.Observe(phase, true);
        Started();
        return true;
    }

    private void Started()
    {
        localReady = false;
        published = "";
        ready.Clear();
        Notice($"Run {Round} started.");
    }

    public void FinishRun()
    {
        if (!IsHost || !Running) return;
        if (Listed) ServerList.Withdraw(lobby);
        Listed = false;
        if (!steam!.Current) return;
        SteamAPI_ISteamMatchmaking_SetLobbyJoinable(MM, lobby, 0);
        SetData(PhaseKey, cycle.EndPhase);
    }

    public void ReturnToLobby()
    {
        if (!Running || !InLobby) return;
        if (IsHost)
        {
            if (!steam!.Current || !SetData(PhaseKey, cycle.OpenPhase) ||
                SteamAPI_ISteamMatchmaking_SetLobbyJoinable(MM, lobby, 1) == 0)
            {
                End("Could not reopen the lobby. Create another one.");
                return;
            }
            Listed = wantPublic;
        }
        cycle.Return();
        nextRefresh = 0;
        Notice("Back in the lobby.");
    }

    private void Refresh()
    {
        nextRefresh = Environment.TickCount64 + 250;
        ulong owner = SteamAPI_ISteamMatchmaking_GetLobbyOwner(MM, lobby);
        if (owner != Host && !Migrate(owner))
        {
            End("The host left the lobby.");
            return;
        }
        int count = SteamAPI_ISteamMatchmaking_GetNumLobbyMembers(MM, lobby);
        if (count is < 1 or > Capacity || Data(VersionKey) != version)
        {
            End("Lobby unavailable or incompatible.");
            return;
        }
        if (!IsHost)
        {
            int action = HostRules.Against(Data(OutKey), Self);
            if (action != 0)
            {
                Ejected = action == 2 ? "You were banned by the host." : "You were kicked by the host.";
                return;
            }
        }
        var roster = new HashSet<ulong>();
        for (int i = 0; i < count; i++)
        {
            ulong id = SteamAPI_ISteamMatchmaking_GetLobbyMemberByIndex(MM, lobby, i);
            if (id != 0) roster.Add(id);
        }
        Occupied = count;
        if (IsHost)
        {
            rules.ReleaseKicks(roster);
            roster.RemoveWhere(rules.Blocks);
            SyncModeration();
        }
        if (!roster.Contains(Self) || !roster.Contains(Host))
        {
            // Steam may list the departure before the new owner. Coop's own
            // host timeout still ends the run if no one takes over.
            if (Running && roster.Contains(Self)) return;
            End("You or the host left the lobby.");
            return;
        }
        // The owner's version is already checked in the lobby data. Steam
        // can deliver member metadata later than the lobby entry callback.
        roster.RemoveWhere(id => id != Self && id != Host && Member(id, VersionKey) != version);
        members = roster.OrderBy(id => id).ToArray();
        links!.SetPeers(roster);
        string phase = Data(PhaseKey);
        if (!IsHost && cycle.Observe(phase, links.Verified(Host), Coop.InStage)) Started();
        if (Running) return;

        // READY is an indicator, not a barrier on starting or joining.
        string signal = $"ready:{Round}";
        string mine = localReady ? signal : "0";
        if (published != mine)
        {
            SetMember(ReadyKey, mine);
            published = mine;
        }
        ready.Clear();
        foreach (ulong id in roster)
        {
            string value = id == Self ? mine : Member(id, ReadyKey);
            if (value == signal) ready.Add(id);
        }
        if (phase != cycle.OpenPhase)
        {
            if (!IsHost && (phase == cycle.EndPhase || LobbyCycle.IsRun(phase, out _)))
                Status = links.Verified(Host) ? "Waiting for the next run." : "Connecting to host...";
            return;
        }
        Status = !IsHost ? "Waiting for the host to start."
            : Listed ? "Public game. Start anytime."
            : "Private lobby. Invite friends or start now.";
    }

    // Steam picks the next owner when the host leaves. Follow it, or refuse to
    // own a run this game can't host so Steam hands it to the next member.
    private bool Migrate(ulong owner)
    {
        if (owner == 0 || (owner == Self && Running && CanTakeOver?.Invoke() != true)) return false;
        log($"Lobby host changed from {Host} to {owner}.");
        Host = owner;
        connectUntil = 0;
        ready.Clear();
        localReady = false;
        published = "";
        if (owner == Self)
        {
            rules.Clear();
            posted = "";
            Listed = wantPublic = false;
            if (!Running) Status = "Private lobby. Invite friends or start now.";
        }
        return true;
    }

    public bool Send(ulong peer, byte[] data, bool reliable)
    {
        if (links == null || peer == Self || !steam!.Current) return false;
        int result = links.Send(peer, data, reliable);
        if (result != 1 && Environment.TickCount64 >= nextLog)
        {
            nextLog = Environment.TickCount64 + 2000;
            log($"P2P send to {peer} failed (EResult {result}).");
        }
        return result == 1;
    }

    private void Deliver(ulong peer, byte[] data) => Packet?.Invoke(peer, data);

    private string Data(string key) => Marshal.PtrToStringUTF8(SteamAPI_ISteamMatchmaking_GetLobbyData(MM, lobby, key)) ?? "";
    private bool SetData(string key, string value) => SteamAPI_ISteamMatchmaking_SetLobbyData(MM, lobby, key, value) != 0;
    private string Member(ulong id, string key) => Marshal.PtrToStringUTF8(SteamAPI_ISteamMatchmaking_GetLobbyMemberData(MM, lobby, id, key)) ?? "";
    private void SetMember(string key, string value) => SteamAPI_ISteamMatchmaking_SetLobbyMemberData(MM, lobby, key, value);

    private void Notice(string message)
    {
        if (Status != message) log(message);
        Status = message;
    }

    public void Leave()
    {
        End("Left the lobby.");
        Status = InviteHint;
    }

    private void End(string message)
    {
        cancelled = pending != 0;
        bool available = steam?.Current == true;
        ulong publishedLobby = Listed ? lobby : 0;
        links?.Shutdown(available);
        links = null;
        if (InLobby && available) SteamAPI_ISteamMatchmaking_LeaveLobby(MM, lobby);
        lobby = Host = 0;
        Occupied = 0;
        cycle.Clear();
        localReady = Listed = wantPublic = false;
        rules.Clear();
        posted = "";
        if (publishedLobby != 0) ServerList.Withdraw(publishedLobby);
        published = "";
        members = Array.Empty<ulong>();
        ready.Clear();
        Notice(message);
    }

    private void Disconnect()
    {
        if (InLobby) orphan = lobby;
        End(Status);
        steam?.Dispose();
        steam = null;
        pending = 0;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        Packet = null;
        Disconnect();
    }
}
