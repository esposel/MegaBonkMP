#nullable enable
using System;
using System.Runtime.InteropServices;

namespace MegaBonkMP;

// steam_api_flat.h, Steamworks SDK 1.60 (Windows x64). C++ bool is one byte.
internal static class SteamNative
{
    private const string Lib = "steam_api64";
    private const CallingConvention C = CallingConvention.Cdecl;
    private const UnmanagedType Utf8 = UnmanagedType.LPUTF8Str;

    [DllImport(Lib, CallingConvention = C)] internal static extern int SteamAPI_GetHSteamPipe();
    [DllImport(Lib, CallingConvention = C)] internal static extern int SteamAPI_GetHSteamUser();
    [DllImport(Lib, CallingConvention = C)] internal static extern IntPtr SteamClient();
    [DllImport(Lib, CallingConvention = C)] internal static extern IntPtr SteamAPI_SteamUser_v023();
    [DllImport(Lib, CallingConvention = C)] internal static extern IntPtr SteamAPI_SteamApps_v008();
    [DllImport(Lib, CallingConvention = C)] internal static extern IntPtr SteamAPI_SteamNetworkingSockets_SteamAPI_v012();
    [DllImport(Lib, CallingConvention = C)] internal static extern IntPtr SteamAPI_SteamNetworkingUtils_SteamAPI_v004();
    [DllImport(Lib, CallingConvention = C)] internal static extern ulong SteamAPI_ISteamUser_GetSteamID(IntPtr user);
    [DllImport(Lib, CallingConvention = C)] internal static extern byte SteamAPI_ISteamUser_BLoggedOn(IntPtr user);
    [DllImport(Lib, CallingConvention = C)] internal static extern int SteamAPI_ISteamApps_GetAppBuildId(IntPtr apps);
    [DllImport(Lib, CallingConvention = C)] internal static extern int SteamAPI_ISteamApps_GetLaunchCommandLine(IntPtr apps, [Out] byte[] buffer, int size);
    [DllImport(Lib, CallingConvention = C)] internal static extern void SteamAPI_ISteamNetworkingUtils_InitRelayNetworkAccess(IntPtr utils);

    [DllImport(Lib, CallingConvention = C)] internal static extern int SteamAPI_ISteamClient_CreateSteamPipe(IntPtr client);
    [DllImport(Lib, CallingConvention = C)] internal static extern int SteamAPI_ISteamClient_ConnectToGlobalUser(IntPtr client, int pipe);
    [DllImport(Lib, CallingConvention = C)] internal static extern void SteamAPI_ISteamClient_ReleaseUser(IntPtr client, int pipe, int user);
    [DllImport(Lib, CallingConvention = C)] internal static extern byte SteamAPI_ISteamClient_BReleaseSteamPipe(IntPtr client, int pipe);
    [DllImport(Lib, CallingConvention = C)] internal static extern IntPtr SteamAPI_ISteamClient_GetISteamMatchmaking(IntPtr client, int user, int pipe, [MarshalAs(Utf8)] string version);
    [DllImport(Lib, CallingConvention = C)] internal static extern IntPtr SteamAPI_ISteamClient_GetISteamFriends(IntPtr client, int user, int pipe, [MarshalAs(Utf8)] string version);

    [StructLayout(LayoutKind.Sequential)]
    internal struct CallbackMsg
    {
        internal int User, Id;
        internal IntPtr Data;
        internal int Size;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct CallCompleted
    {
        internal ulong Handle;
        internal int Callback, Size;
    }

    // LobbyCreated_t (16 bytes) and LobbyEnter_t (24 bytes), respectively.
    [StructLayout(LayoutKind.Explicit, Size = 24)]
    internal struct LobbyResult
    {
        [FieldOffset(0)] internal int CreateResult;
        [FieldOffset(8)] internal ulong CreatedId;
        [FieldOffset(0)] internal ulong EnteredId;
        [FieldOffset(16)] internal uint EnterResponse;
    }

    [DllImport(Lib, CallingConvention = C)] internal static extern void SteamAPI_ManualDispatch_RunFrame(int pipe);
    [DllImport(Lib, CallingConvention = C)] internal static extern byte SteamAPI_ManualDispatch_GetNextCallback(int pipe, out CallbackMsg message);
    [DllImport(Lib, CallingConvention = C)] internal static extern void SteamAPI_ManualDispatch_FreeLastCallback(int pipe);
    [DllImport(Lib, CallingConvention = C)] internal static extern byte SteamAPI_ManualDispatch_GetAPICallResult(int pipe, ulong call, out LobbyResult data, int size, int callback, out byte failure);

    [DllImport(Lib, CallingConvention = C)] internal static extern void SteamAPI_ISteamFriends_ActivateGameOverlayInviteDialog(IntPtr friends, ulong lobby);
    [DllImport(Lib, CallingConvention = C)] internal static extern IntPtr SteamAPI_ISteamFriends_GetFriendPersonaName(IntPtr friends, ulong id);
    [DllImport(Lib, CallingConvention = C)] internal static extern ulong SteamAPI_ISteamMatchmaking_CreateLobby(IntPtr mm, int type, int maxMembers);
    [DllImport(Lib, CallingConvention = C)] internal static extern ulong SteamAPI_ISteamMatchmaking_JoinLobby(IntPtr mm, ulong lobby);
    [DllImport(Lib, CallingConvention = C)] internal static extern void SteamAPI_ISteamMatchmaking_LeaveLobby(IntPtr mm, ulong lobby);
    [DllImport(Lib, CallingConvention = C)] internal static extern byte SteamAPI_ISteamMatchmaking_SetLobbyJoinable(IntPtr mm, ulong lobby, byte joinable);
    [DllImport(Lib, CallingConvention = C)] internal static extern ulong SteamAPI_ISteamMatchmaking_GetLobbyOwner(IntPtr mm, ulong lobby);
    [DllImport(Lib, CallingConvention = C)] internal static extern int SteamAPI_ISteamMatchmaking_GetNumLobbyMembers(IntPtr mm, ulong lobby);
    [DllImport(Lib, CallingConvention = C)] internal static extern ulong SteamAPI_ISteamMatchmaking_GetLobbyMemberByIndex(IntPtr mm, ulong lobby, int index);
    [DllImport(Lib, CallingConvention = C)] internal static extern IntPtr SteamAPI_ISteamMatchmaking_GetLobbyData(IntPtr mm, ulong lobby, [MarshalAs(Utf8)] string key);
    [DllImport(Lib, CallingConvention = C)] internal static extern byte SteamAPI_ISteamMatchmaking_SetLobbyData(IntPtr mm, ulong lobby, [MarshalAs(Utf8)] string key, [MarshalAs(Utf8)] string value);
    [DllImport(Lib, CallingConvention = C)] internal static extern IntPtr SteamAPI_ISteamMatchmaking_GetLobbyMemberData(IntPtr mm, ulong lobby, ulong peer, [MarshalAs(Utf8)] string key);
    [DllImport(Lib, CallingConvention = C)] internal static extern void SteamAPI_ISteamMatchmaking_SetLobbyMemberData(IntPtr mm, ulong lobby, [MarshalAs(Utf8)] string key, [MarshalAs(Utf8)] string value);

    [StructLayout(LayoutKind.Sequential, Size = 136, Pack = 1)]
    internal struct Identity { }

    [StructLayout(LayoutKind.Explicit, Size = 696)]
    internal struct ConnectionInfo
    {
        [FieldOffset(0)] internal Identity Remote;
        [FieldOffset(144)] internal uint ListenSocket;
        [FieldOffset(176)] internal int State;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct SocketOption
    {
        internal int Key, Type;
        internal IntPtr Value;
    }

    [UnmanagedFunctionPointer(C)]
    internal delegate void ConnectionChanged(IntPtr change);

    // Prefix of SteamNetworkingMessage_t, read only while holding a received message.
    [StructLayout(LayoutKind.Sequential)]
    internal struct Message
    {
        internal IntPtr Data;
        internal int Size;
        internal uint Connection;
    }

    [DllImport(Lib, CallingConvention = C)] internal static extern void SteamAPI_SteamNetworkingIdentity_SetSteamID64(ref Identity identity, ulong peer);
    [DllImport(Lib, CallingConvention = C)] internal static extern ulong SteamAPI_SteamNetworkingIdentity_GetSteamID64(ref Identity identity);
    [DllImport(Lib, CallingConvention = C)] internal static extern uint SteamAPI_ISteamNetworkingSockets_CreateListenSocketP2P(IntPtr sockets, int port, int count, ref SocketOption option);
    [DllImport(Lib, CallingConvention = C)] internal static extern uint SteamAPI_ISteamNetworkingSockets_ConnectP2P(IntPtr sockets, ref Identity identity, int port, int count, IntPtr options);
    [DllImport(Lib, CallingConvention = C)] internal static extern int SteamAPI_ISteamNetworkingSockets_AcceptConnection(IntPtr sockets, uint connection);
    [DllImport(Lib, CallingConvention = C)] internal static extern byte SteamAPI_ISteamNetworkingSockets_CloseConnection(IntPtr sockets, uint connection, int reason, IntPtr debug, byte linger);
    [DllImport(Lib, CallingConvention = C)] internal static extern byte SteamAPI_ISteamNetworkingSockets_CloseListenSocket(IntPtr sockets, uint socket);
    [DllImport(Lib, CallingConvention = C)] internal static extern byte SteamAPI_ISteamNetworkingSockets_GetConnectionInfo(IntPtr sockets, uint connection, out ConnectionInfo info);
    [DllImport(Lib, CallingConvention = C)] internal static extern int SteamAPI_ISteamNetworkingSockets_SendMessageToConnection(IntPtr sockets, uint connection, [In] byte[] data, uint size, int flags, IntPtr number);
    [DllImport(Lib, CallingConvention = C)] internal static extern int SteamAPI_ISteamNetworkingSockets_ReceiveMessagesOnConnection(IntPtr sockets, uint connection, out IntPtr message, int maxMessages);
    [DllImport(Lib, CallingConvention = C)] internal static extern void SteamAPI_SteamNetworkingMessage_t_Release(IntPtr message);
}
