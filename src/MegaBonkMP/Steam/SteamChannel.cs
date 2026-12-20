#nullable enable
using System;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using static MegaBonkMP.SteamNative;

namespace MegaBonkMP;

// The game's Steamworks.NET 2024.8 dispatcher already enabled manual dispatch.
// Never pump its pipe, register a global handler, or change Steam's lifecycle.
// Create/attach/release this separate pipe only from the Unity main thread.
internal sealed class SteamChannel : IDisposable
{
    private const int JoinRequested = 333, ApiCallCompleted = 703, LobbyCreated = 513, LobbyEntered = 504;
    private const int NewUrlLaunchParameters = 1014;
    private readonly IntPtr client, user;
    private readonly int gamePipe, gameUser, pipeUser;
    private int pipe;

    internal readonly IntPtr Matchmaking, Friends, Sockets;
    internal readonly ulong Self;
    internal readonly int Build;
    internal bool LobbyChanged { get; private set; }

    internal bool Current => gamePipe != 0 && gamePipe == SteamAPI_GetHSteamPipe()
        && gameUser != 0 && gameUser == SteamAPI_GetHSteamUser();
    internal bool Online => Current && SteamAPI_ISteamUser_BLoggedOn(user) != 0
        && SteamAPI_ISteamUser_GetSteamID(user) == Self;

    internal SteamChannel()
    {
        gamePipe = SteamAPI_GetHSteamPipe();
        gameUser = SteamAPI_GetHSteamUser();
        if (gamePipe == 0 || gameUser == 0)
            throw new InvalidOperationException("Waiting for the game to connect to Steam.");

        client = Require(SteamClient());
        user = Require(SteamAPI_SteamUser_v023());
        Self = SteamAPI_ISteamUser_GetSteamID(user);
        if (Self == 0 || !Online)
            throw new InvalidOperationException("Disconnected from Steam.");
        Build = SteamAPI_ISteamApps_GetAppBuildId(Require(SteamAPI_SteamApps_v008()));
        if (Build <= 0)
            throw new InvalidOperationException("Steam build ID unavailable.");
        Sockets = Require(SteamAPI_SteamNetworkingSockets_SteamAPI_v012());
        SteamAPI_ISteamNetworkingUtils_InitRelayNetworkAccess(Require(SteamAPI_SteamNetworkingUtils_SteamAPI_v004()));

        pipe = SteamAPI_ISteamClient_CreateSteamPipe(client);
        if (pipe == 0 || pipe == gamePipe)
            throw new InvalidOperationException("Dedicated Steam channel unavailable.");
        try
        {
            pipeUser = SteamAPI_ISteamClient_ConnectToGlobalUser(client, pipe);
            if (pipeUser == 0)
                throw new InvalidOperationException("Could not connect to the Steam channel.");
            Matchmaking = Require(SteamAPI_ISteamClient_GetISteamMatchmaking(client, pipeUser, pipe, "SteamMatchMaking009"));
            Friends = Require(SteamAPI_ISteamClient_GetISteamFriends(client, pipeUser, pipe, "SteamFriends017"));
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private static IntPtr Require(IntPtr api) => api != IntPtr.Zero
        ? api : throw new InvalidOperationException("Steamworks 1.60 interface unavailable.");

    internal static ulong LaunchLobby()
    {
        ulong id = ParseLobby(Environment.GetCommandLineArgs());
        return id != 0 ? id : UrlLobby();
    }

    private static ulong UrlLobby()
    {
        byte[] bytes = new byte[4096];
        int n = SteamAPI_ISteamApps_GetLaunchCommandLine(Require(SteamAPI_SteamApps_v008()), bytes, bytes.Length);
        return n > 0 && n <= bytes.Length
            ? ParseLobby(Encoding.UTF8.GetString(bytes, 0, n).TrimEnd('\0').Split(' ', StringSplitOptions.RemoveEmptyEntries))
            : 0;
    }

    private static ulong ParseLobby(string[] args)
    {
        for (int i = 0; i + 1 < args.Length; i++)
            if (args[i].Equals("+connect_lobby", StringComparison.OrdinalIgnoreCase)
                && ulong.TryParse(args[i + 1].Trim('"'), NumberStyles.None, CultureInfo.InvariantCulture, out ulong id)
                && IsLobby(id))
                return id;
        return 0;
    }

    // EAccountType.Chat, k_EChatInstanceFlagLobby, nonzero universe and account.
    private static bool IsLobby(ulong id) => (id >> 56) != 0 && ((id >> 52) & 15) == 8
        && (id & (1UL << 50)) != 0 && (uint)id != 0;

    // Return only our call result, after releasing its native callback buffer.
    internal bool Pump(ulong pending, ulong target, out ulong invite, out ulong entered, out string? error)
    {
        invite = entered = 0;
        error = null;
        LobbyChanged = false;
        if (pipe == 0 || pipe == SteamAPI_GetHSteamPipe() || !Current)
            throw new InvalidOperationException("Invalid Steam channel.");
        SteamAPI_ManualDispatch_RunFrame(pipe);
        for (int i = 0; i < 128 && SteamAPI_ManualDispatch_GetNextCallback(pipe, out var message) != 0; i++)
        {
            try
            {
                if (message.User != 0 && message.User != pipeUser) continue;
                if (message.Id == NewUrlLaunchParameters)
                {
                    ulong id = UrlLobby();
                    if (id != 0) invite = id;
                }
                if (message.Data == IntPtr.Zero) continue;
                // LobbyDataUpdate_t, LobbyChatUpdate_t, LobbyKicked_t
                if (message.Id is 505 or 506 or 512) LobbyChanged = true;
                if (message.Id == JoinRequested && message.Size == 16)
                {
                    ulong id = unchecked((ulong)Marshal.ReadInt64(message.Data));
                    if (IsLobby(id)) invite = id;
                }
                if (pending == 0 || message.Id != ApiCallCompleted || message.Size != 16) continue;
                var call = Marshal.PtrToStructure<CallCompleted>(message.Data);
                if (call.Handle != pending) continue;

                bool creating = target == 0;
                if (call.Callback != (creating ? LobbyCreated : LobbyEntered) || call.Size != (creating ? 16 : 24)
                    || SteamAPI_ManualDispatch_GetAPICallResult(pipe, pending, out var result, call.Size, call.Callback, out var failed) == 0
                    || failed != 0)
                    error = "Could not retrieve the Steam response.";
                else if (creating && result.CreateResult != 1)
                    error = $"Steam rejected lobby creation ({result.CreateResult}).";
                else if (!creating && (result.EnterResponse != 1 || result.EnteredId != target))
                    error = $"Steam denied lobby entry ({result.EnterResponse}).";
                else
                {
                    entered = creating ? result.CreatedId : result.EnteredId;
                    if (!IsLobby(entered)) error = "Invalid lobby ID.";
                }
                return true;
            }
            finally
            {
                SteamAPI_ManualDispatch_FreeLastCallback(pipe);
            }
        }
        return false;
    }

    public void Dispose()
    {
        int owned = pipe;
        pipe = 0;
        if (owned == 0 || owned == gamePipe || !Current) return;
        if (pipeUser != 0) SteamAPI_ISteamClient_ReleaseUser(client, owned, pipeUser);
        SteamAPI_ISteamClient_BReleaseSteamPipe(client, owned);
    }
}
