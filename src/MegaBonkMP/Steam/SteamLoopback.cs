using System.Runtime.InteropServices;
using static MegaBonkMP.SteamNative;

namespace MegaBonkMP;

// Local Steam sockets never join matchmaking or take up a Steam lobby slot.
internal static class SteamLoopback
{
    [DllImport("steam_api64", CallingConvention = CallingConvention.Cdecl)]
    static extern byte SteamAPI_ISteamNetworkingSockets_CreateSocketPair(
        IntPtr sockets, out uint first, out uint second, byte network, IntPtr a, IntPtr b);

    internal sealed class Pair : IDisposable
    {
        readonly IntPtr sockets = SteamAPI_SteamNetworkingSockets_SteamAPI_v012();
        readonly uint host, peer;
        bool closed;

        internal Pair()
        {
            if (sockets == IntPtr.Zero || SteamAPI_ISteamNetworkingSockets_CreateSocketPair(
                    sockets, out host, out peer, 0, IntPtr.Zero, IntPtr.Zero) == 0)
                throw new IOException("Could not create a test socket pair.");
            try
            {
                if (SteamAPI_ISteamNetworkingSockets_GetConnectionInfo(sockets, host, out var info) == 0 ||
                    info.State != 3) throw new IOException("Invalid Steam connection state.");
                var hello = System.Text.Encoding.ASCII.GetBytes("MegaBonkMP/local-test");
                Exchange(sockets, host, peer, 8, hello);
                Exchange(sockets, peer, host, 8, hello);
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        // Flags as Steam defines them: 8 is reliable, 1 is unreliable without Nagle.
        internal byte[] ToHost(byte[] data, bool reliable = false)
        {
            if (closed) throw new ObjectDisposedException(nameof(Pair));
            return Exchange(sockets, peer, host, reliable ? 8 : 1, data);
        }

        internal byte[] ToPeer(byte[] data, bool reliable)
        {
            if (closed) throw new ObjectDisposedException(nameof(Pair));
            return Exchange(sockets, host, peer, reliable ? 8 : 1, data);
        }

        public void Dispose()
        {
            if (closed) return;
            closed = true;
            if (SteamAPI_GetHSteamPipe() == 0) return;
            SteamAPI_ISteamNetworkingSockets_CloseConnection(sockets, host, 1000, IntPtr.Zero, 0);
            SteamAPI_ISteamNetworkingSockets_CloseConnection(sockets, peer, 1000, IntPtr.Zero, 0);
        }
    }

    internal static void Run()
    {
        var pairs = new List<Pair>();
        try
        {
            for (byte i = 1; i <= 3; i++)
            {
                pairs.Add(new Pair());
                if (i == 2) continue;
                foreach (var pair in pairs) pair.ToHost(new byte[] { 1, 0, 0, 0, 10, i });
                Coop.Log($"Steam loopback: round trip confirmed for {i + 1} endpoints.");
            }
        }
        finally
        {
            foreach (var pair in pairs) pair.Dispose();
        }
    }

    static byte[] Exchange(IntPtr sockets, uint from, uint to, int flags, byte[] data)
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
            return copy;
        }
        finally { SteamAPI_SteamNetworkingMessage_t_Release(ptr); }
    }
}
