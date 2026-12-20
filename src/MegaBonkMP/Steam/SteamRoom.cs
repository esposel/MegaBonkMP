#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using static MegaBonkMP.SteamNative;

namespace MegaBonkMP;

// All public operations, including Dispose and Packet delivery, run on the main thread.
internal sealed class SteamRoom : IDisposable
{
    private const int Capacity = 4;
    private const string InviteHint = "Or accept a Steam invite.";
    private const string Protocol = "MegaBonkMP/1";
    private const string VersionKey = "mbmp.version", PhaseKey = "mbmp.phase", ReadyKey = "mbmp.ready";
    private readonly Action<string> log;
    private readonly HashSet<ulong> ready = new();
    private SteamChannel? steam;
    private SteamLinks? links;
    private ulong lobby, pending, target;
    private long retryAt, deadline, nextRefresh, nextLog;
    private bool disposed, launchChecked, cancelled, localReady;
    private ulong[] members = Array.Empty<ulong>();
    private string version = "", published = "";

    public SteamRoom(Action<string> log) => this.log = log ?? throw new ArgumentNullException(nameof(log));
    public event Action<ulong, byte[]>? Packet;
    public ulong Self => steam?.Self ?? 0;
    public ulong Host { get; private set; }
    public bool InLobby => lobby != 0;
    public bool IsHost => InLobby && Host == Self;
    public bool Running { get; private set; }
    public bool CanStart { get; private set; }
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
            if (invite != 0 && invite != lobby && pending == 0 && !Running)
            {
                if (InLobby) Leave();
                Begin(invite);
            }
            if (!InLobby) return;
            if (steam.LobbyChanged || Environment.TickCount64 >= nextRefresh) Refresh();
            if (links == null) return;
            links.Tick(Running, Deliver);
            if (links == null) return;
            if (Running && !IsHost && !links.Verified(Host)) End("Lost connection to the host.");
            else if (!Running && CanStart && !links.ConnectedToAll(members)) CanStart = false;
        }
        catch (Exception ex) when (ex is InvalidOperationException or DllNotFoundException
            or EntryPointNotFoundException or BadImageFormatException)
        {
            Disconnect();
            retryAt = Environment.TickCount64 + 3000;
            Notice(ex.Message);
        }
    }

    public void Create()
    {
        if (disposed || InLobby || pending != 0) return;
        if (steam == null || !steam.Online) { Notice("Waiting for Steam..."); return; }
        Begin(0);
    }

    private void Begin(ulong id)
    {
        cancelled = false;
        target = id;
        deadline = Environment.TickCount64 + 30000;
        pending = id == 0
            ? SteamAPI_ISteamMatchmaking_CreateLobby(MM, 0, Capacity) // k_ELobbyTypePrivate
            : SteamAPI_ISteamMatchmaking_JoinLobby(MM, id);
        Notice(pending == 0 ? "Steam rejected the request." : id == 0 ? "Creating private lobby..." : "Joining lobby...");
    }

    private void Enter(ulong id, bool created)
    {
        lobby = id;
        Host = SteamAPI_ISteamMatchmaking_GetLobbyOwner(MM, lobby);
        if (Host == 0 || created != IsHost) { End("Lobby host unavailable."); return; }
        version = $"{Protocol}:{steam!.Build}:{Host}";
        if (created)
        {
            if (!SetData(VersionKey, version) || !SetData(PhaseKey, "open"))
            {
                End("Could not set up the lobby.");
                return;
            }
        }
        else if (Data(VersionKey) != version || Data(PhaseKey) != "open")
        {
            End("Run already started or game/mod versions don't match.");
            return;
        }
        links = new SteamLinks(steam, lobby, Encoding.ASCII.GetBytes($"{version}:{lobby}"));
        SetMember(VersionKey, version);
        Refresh();
    }

    public void Invite()
    {
        if (IsHost && !Running && members.Length < Capacity && steam!.Current)
            SteamAPI_ISteamFriends_ActivateGameOverlayInviteDialog(steam.Friends, lobby);
    }

    public void Ready(bool ready)
    {
        if (!InLobby || Running || !steam!.Current) return;
        localReady = ready;
        Refresh();
    }

    public void StartRun()
    {
        if (!IsHost || Running || !steam!.Current) return;
        Refresh();
        if (!CanStart) return;
        // Closing this listen socket would also kill accepted connections.
        // Keep it alive and reject new connections, even if an invite was in flight.
        if (SteamAPI_ISteamMatchmaking_SetLobbyJoinable(MM, lobby, 0) == 0
            || !SetData(PhaseKey, "run:" + string.Join(",", members)))
        {
            End("Could not lock the lobby.");
            return;
        }
        Start();
    }

    private void Start()
    {
        Running = true;
        CanStart = false;
        Notice("Run started.");
    }

    private void Refresh()
    {
        nextRefresh = Environment.TickCount64 + 250;
        if (SteamAPI_ISteamMatchmaking_GetLobbyOwner(MM, lobby) != Host)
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
        var roster = new HashSet<ulong>();
        for (int i = 0; i < count; i++)
        {
            ulong id = SteamAPI_ISteamMatchmaking_GetLobbyMemberByIndex(MM, lobby, i);
            if (id != 0 && (!Running || members.Contains(id))) roster.Add(id);
        }
        if (!roster.Contains(Self) || !roster.Contains(Host))
        {
            End("You or the host left the lobby.");
            return;
        }
        // A dead connection may linger in Steam's member list until its timeout.
        // Never wait for such a player to load a stage or allow it to rejoin.
        if (Running)
        {
            roster.RemoveWhere(id => id != Self && (!links!.Verified(id) || Member(id, VersionKey) != version));
            if (!roster.Contains(Host)) { End("Lost connection to the host."); return; }
            ready.IntersectWith(roster);
        }
        members = roster.OrderBy(id => id).ToArray();
        if (!Running) roster.RemoveWhere(id => id != Self && Member(id, VersionKey) != version);
        links!.SetPeers(roster, Running);
        if (Running) return;

        // A peer confirms readiness for this exact roster only after every
        // authenticated link has exchanged the lobby/build/protocol hello.
        string ids = string.Join(",", members);
        string confirmed = "1:" + ids;
        bool connected = roster.Count == count && links.ConnectedToAll(members);
        string mine = !localReady ? "0" : connected ? confirmed : "1";
        if (published != mine)
        {
            SetMember(ReadyKey, mine);
            published = mine;
        }
        ready.Clear();
        bool allConfirmed = true;
        foreach (ulong id in roster)
        {
            string value = id == Self ? mine : Member(id, ReadyKey);
            if (value == "1" || value == confirmed) ready.Add(id);
            if (value != confirmed) allConfirmed = false;
        }
        CanStart = IsHost && count >= 2 && connected && allConfirmed;
        string phase = Data(PhaseKey);
        if (phase != "open")
        {
            if (!IsHost && phase == "run:" + ids && localReady && connected) Start();
            else End("Lobby locked or player list changed.");
            return;
        }
        Status = count == 1 ? "Private lobby. Invite a friend."
            : !connected ? "Connecting players via Steam..."
            : !allConfirmed ? "Waiting for everyone to ready up."
            : IsHost ? "Everyone's ready! Start the run." : "Waiting for the host to start.";
    }

    public void Send(ulong peer, byte[] data, bool reliable)
    {
        if (links == null || peer == Self || !steam!.Current) return;
        int result = links.Send(peer, data, reliable);
        if (result != 1 && Environment.TickCount64 >= nextLog)
        {
            nextLog = Environment.TickCount64 + 2000;
            log($"P2P send to {peer} failed (EResult {result}).");
        }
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
        links?.Shutdown(available);
        links = null;
        if (InLobby && available) SteamAPI_ISteamMatchmaking_LeaveLobby(MM, lobby);
        lobby = Host = 0;
        Running = CanStart = localReady = false;
        published = "";
        members = Array.Empty<ulong>();
        ready.Clear();
        Notice(message);
    }

    private void Disconnect()
    {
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
