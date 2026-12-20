#nullable enable
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using static MegaBonkMP.SteamNative;

namespace MegaBonkMP;

// One connection per unordered pair. Higher SteamID dials lower SteamID.
// No global socket callback or polling group is shared with the game.
internal sealed class SteamLinks
{
    private const int Connecting = 1, Connected = 3, Reliable = 8, UnreliableNoNagle = 1;
    private const int MaxPacket = 512 * 1024;
    private sealed class Link
    {
        internal uint Handle;
        internal long RetryAt, Deadline;
        internal bool SentHello, Verified;
    }

    // Native callbacks can arrive after CloseListenSocket. Keep the thunk rooted
    // for process lifetime; never retain a room after its listener is removed.
    private static readonly ConnectionChanged Callback = OnConnectionChanged;
    private static readonly ConcurrentDictionary<uint, ConcurrentQueue<uint>> Listeners = new();
    private readonly ConcurrentQueue<uint> incoming = new();
    private readonly Dictionary<ulong, Link> peers = new();
    private readonly IntPtr sockets;
    private readonly ulong self;
    private readonly int port;
    private readonly byte[] hello;
    private uint listener;

    internal SteamLinks(SteamChannel steam, ulong lobby, byte[] hello)
    {
        sockets = steam.Sockets;
        self = steam.Self;
        this.hello = hello;
        // The SDK recommends small (<1000) virtual ports. These are not UDP ports.
        port = 100 + (int)(lobby % 900);
        // k_ESteamNetworkingConfig_Callback_ConnectionStatusChanged, Ptr
        var option = new SocketOption { Key = 201, Type = 5, Value = Marshal.GetFunctionPointerForDelegate(Callback) };
        listener = SteamAPI_ISteamNetworkingSockets_CreateListenSocketP2P(sockets, port, 1, ref option);
        if (listener == 0) throw new InvalidOperationException("Could not open the lobby's P2P port.");
        Listeners[listener] = incoming;
    }

    private static void OnConnectionChanged(IntPtr change)
    {
        try
        {
            // SteamNetConnectionStatusChangedCallback_t: handle, padding, info, old state.
            if (change == IntPtr.Zero || Marshal.ReadInt32(change, 8 + 176) != Connecting) return;
            uint socket = unchecked((uint)Marshal.ReadInt32(change, 8 + 144));
            if (Listeners.TryGetValue(socket, out var queue))
                queue.Enqueue(unchecked((uint)Marshal.ReadInt32(change)));
        }
        catch (Exception) { /* Never unwind across a native callback. */ }
    }

    internal bool Verified(ulong id) => peers.TryGetValue(id, out var link) && link.Verified;
    internal bool ConnectedToAll(ulong[] members)
    {
        foreach (var id in members)
            if (id != self && !Verified(id)) return false;
        return true;
    }

    internal void SetPeers(HashSet<ulong> compatible, bool running)
    {
        foreach (var pair in peers)
        {
            if (compatible.Contains(pair.Key)) continue;
            Close(pair.Value.Handle);
            peers.Remove(pair.Key);
        }
        if (running) return;
        foreach (ulong id in compatible)
            if (id != self && !peers.ContainsKey(id)) peers.Add(id, new Link());
    }

    internal void Tick(bool running, Action<ulong, byte[]> deliver)
    {
        long now = Environment.TickCount64;
        for (int i = 0; i < 32 && incoming.TryDequeue(out uint handle); i++)
        {
            if (SteamAPI_ISteamNetworkingSockets_GetConnectionInfo(sockets, handle, out var info) == 0
                || info.ListenSocket != listener) continue;
            ulong peer = SteamAPI_SteamNetworkingIdentity_GetSteamID64(ref info.Remote);
            if (running || info.State != Connecting || peer <= self || !peers.TryGetValue(peer, out var link)
                || link.Handle != 0 || SteamAPI_ISteamNetworkingSockets_AcceptConnection(sockets, handle) != 1)
            {
                Close(handle);
                continue;
            }
            link.Handle = handle;
            link.Deadline = now + 20000;
        }

        foreach (var pair in peers)
        {
            var link = pair.Value;
            if (link.Handle == 0)
            {
                if (running || self < pair.Key || now < link.RetryAt) continue;
                Identity identity = default;
                SteamAPI_SteamNetworkingIdentity_SetSteamID64(ref identity, pair.Key);
                link.Handle = SteamAPI_ISteamNetworkingSockets_ConnectP2P(sockets, ref identity, port, 0, IntPtr.Zero);
                link.Deadline = now + 20000;
                link.RetryAt = now + 1500;
                if (link.Handle == 0) continue;
            }
            if (!Poll(pair.Key, link, now, deliver))
            {
                Close(link.Handle);
                link.Handle = 0;
                link.Verified = link.SentHello = false;
                link.RetryAt = now + 1500;
            }
            if (listener == 0) return; // A Packet handler may call Leave/Dispose.
        }
    }

    private bool Poll(ulong peer, Link link, long now, Action<ulong, byte[]> deliver)
    {
        if ((!link.Verified && now >= link.Deadline)
            || SteamAPI_ISteamNetworkingSockets_GetConnectionInfo(sockets, link.Handle, out var info) == 0
            || info.State is < Connecting or > Connected) return false;
        if (info.State != Connected) return true;
        if (SteamAPI_SteamNetworkingIdentity_GetSteamID64(ref info.Remote) != peer) return false;
        if (!link.SentHello)
        {
            if (Write(link.Handle, hello, true) != 1) return false;
            link.SentHello = true;
        }

        // Cap both work and allocation per peer per frame.
        int budget = 1024 * 1024;
        for (int i = 0; i < 64 && budget > 0; i++)
        {
            int count = SteamAPI_ISteamNetworkingSockets_ReceiveMessagesOnConnection(sockets, link.Handle, out var ptr, 1);
            if (count <= 0) return count == 0;
            byte[] data;
            try
            {
                var message = Marshal.PtrToStructure<Message>(ptr);
                if (message.Connection != link.Handle || message.Data == IntPtr.Zero
                    || message.Size is <= 0 or > MaxPacket) return false;
                data = new byte[message.Size];
                Marshal.Copy(message.Data, data, 0, data.Length);
                budget -= data.Length;
            }
            finally
            {
                SteamAPI_SteamNetworkingMessage_t_Release(ptr);
            }
            if (!link.Verified)
            {
                if (!data.AsSpan().SequenceEqual(hello)) return false;
                link.Verified = true;
            }
            else
            {
                deliver(peer, data);
                if (listener == 0) return true;
            }
        }
        return true;
    }

    internal int Send(ulong peer, byte[] data, bool reliable)
    {
        if (data.Length is <= 0 or > MaxPacket) return 8; // k_EResultInvalidParam
        return peers.TryGetValue(peer, out var link) && link.Verified
            ? Write(link.Handle, data, reliable) : 3; // k_EResultNoConnection
    }

    private int Write(uint handle, byte[] data, bool reliable) =>
        SteamAPI_ISteamNetworkingSockets_SendMessageToConnection(sockets, handle, data, (uint)data.Length,
            reliable ? Reliable : UnreliableNoNagle, IntPtr.Zero);

    private void Close(uint handle)
    {
        if (handle != 0)
            SteamAPI_ISteamNetworkingSockets_CloseConnection(sockets, handle, 1000, IntPtr.Zero, 0);
    }

    internal void Shutdown(bool steamAvailable)
    {
        if (listener == 0) return;
        Listeners.TryRemove(listener, out _);
        if (steamAvailable)
        {
            foreach (var link in peers.Values) Close(link.Handle);
            SteamAPI_ISteamNetworkingSockets_CloseListenSocket(sockets, listener);
        }
        listener = 0;
        peers.Clear();
    }
}
