using System.Runtime.InteropServices;
using static MegaBonkMP.SteamNative;

namespace MegaBonkMP;

// Opt-in diagnostic, only after creating the empty test lobby. The Steam
// in-memory transport needs neither a second account nor any external traffic.
internal static class SteamLoopback
{
    [DllImport("steam_api64", CallingConvention = CallingConvention.Cdecl)]
    static extern byte SteamAPI_ISteamNetworkingSockets_CreateSocketPair(
        IntPtr sockets, out uint first, out uint second, byte network, IntPtr a, IntPtr b);

    internal static void Run()
    {
        var sockets = SteamAPI_SteamNetworkingSockets_SteamAPI_v012();
        var pairs = new List<(uint Host, uint Peer)>();
        try
        {
            for (byte i = 1; i <= 3; i++)
            {
                if (SteamAPI_ISteamNetworkingSockets_CreateSocketPair(sockets, out uint a, out uint b,
                        0, IntPtr.Zero, IntPtr.Zero) == 0)
                    throw new IOException("Could not create a test socket pair.");
                pairs.Add((a, b));
                if (SteamAPI_ISteamNetworkingSockets_GetConnectionInfo(sockets, a, out var info) == 0 ||
                    info.State != 3) throw new IOException("Invalid Steam connection state.");
                if (i == 2) continue;
                foreach (var (host, peer) in pairs)
                {
                    Exchange(sockets, host, peer, 8, new byte[] { 1, 0, 0, 0, 20, i });
                    Exchange(sockets, peer, host, 1, new byte[] { 1, 0, 0, 0, 10, i });
                }
                Coop.Log($"Steam loopback: round trip confirmed for {i + 1} endpoints.");
            }
        }
        finally
        {
            foreach (var (host, peer) in pairs)
            {
                SteamAPI_ISteamNetworkingSockets_CloseConnection(sockets, host, 1000, IntPtr.Zero, 0);
                SteamAPI_ISteamNetworkingSockets_CloseConnection(sockets, peer, 1000, IntPtr.Zero, 0);
            }
        }
    }

    static void Exchange(IntPtr sockets, uint from, uint to, int flags, byte[] data)
    {
        if (SteamAPI_ISteamNetworkingSockets_SendMessageToConnection(sockets, from, data,
                (uint)data.Length, flags, IntPtr.Zero) != 1 ||
            SteamAPI_ISteamNetworkingSockets_ReceiveMessagesOnConnection(sockets, to, out var ptr, 1) != 1)
            throw new IOException("Steam send or receive failed.");
        try
        {
            var message = Marshal.PtrToStructure<Message>(ptr);
            if (message.Size != data.Length || message.Connection != to) throw new InvalidDataException();
            byte[] copy = new byte[data.Length];
            Marshal.Copy(message.Data, copy, 0, copy.Length);
            if (!copy.AsSpan().SequenceEqual(data)) throw new InvalidDataException();
        }
        finally { SteamAPI_SteamNetworkingMessage_t_Release(ptr); }
    }
}
