using System.Diagnostics;
using Bolt;
using ChampionsOfTheSons.Core.Networking;
using RedLoader;
using SonsSdk.Networking;
using UdpKit;

namespace ChampionsOfTheSons.Mod.Net;

/// <summary>
/// The mod's single SonsSdk NetEvent. Payload = one <see cref="ReliableLink"/> packet, length-prefixed: a
/// <see cref="MessageCodec"/> message sent plain or numbered, or an acknowledgement. SonsSdk sends each packet once as a
/// bare datagram, so messages that must arrive (<see cref="Delivery.MustArrive"/>) are numbered, acknowledged and sent
/// again until they are (COS-227). Handlers subscribe to <see cref="Received"/>.
/// </summary>
public sealed class CotsNetEvent : Packets.NetEvent
{
    public static readonly CotsNetEvent Instance = new();

    public override string Id => "ChampionsOfTheSons";

    private static Action<IMessage, BoltConnection>[] _handlers = Array.Empty<Action<IMessage, BoltConnection>>();

    /// <summary>A decoded message and the Bolt connection it arrived on (on a client this is the host's connection).
    /// Each subscriber is called on its own: one that throws does not keep the message from the others.</summary>
    public static event Action<IMessage, BoltConnection>? Received
    {
        add { if (value != null) _handlers = _handlers.Append(value).ToArray(); }
        remove { if (value != null) _handlers = _handlers.Where(h => h != value).ToArray(); }
    }

    private sealed class Peer
    {
        public readonly ReliableLink Link = new();
        public BoltConnection? Connection; // null: the host, seen from a client
    }

    // Host: one link per client, by the native connection (interop hands out a new wrapper per callback). Client: the host's.
    private static readonly Dictionary<IntPtr, Peer> Clients = new();
    private static Peer _host = new();
    private static readonly Stopwatch Clock = Stopwatch.StartNew();
    private static readonly List<byte[]> Due = new(), Out = new();

    private static double Now => Clock.Elapsed.TotalSeconds;

    /// <summary>Messages sent again, and given up on, since the session started (diagnostics).</summary>
    public static int Resent => _host.Link.Resent + Clients.Values.Sum(p => p.Link.Resent);
    public static int Lost => _host.Link.Lost + Clients.Values.Sum(p => p.Link.Lost);

    /// <summary>A new session: every link starts over.</summary>
    public static void ResetLinks()
    {
        Clients.Clear();
        _host = new Peer();
    }

    /// <summary>Host: this client is new or gone; its numbering starts over.</summary>
    public static void ResetLink(BoltConnection connection)
    {
        if (connection != null) Clients.Remove(connection.Pointer);
    }

    private static Peer PeerOf(BoltConnection connection)
    {
        if (!Clients.TryGetValue(connection.Pointer, out var p)) Clients[connection.Pointer] = p = new Peer();
        p.Connection = connection;
        return p;
    }

    /// <summary>To the host (a client's only target) or, from the host, to every client unnumbered.</summary>
    public void Send(IMessage message, GlobalTargets targets)
    {
        var data = MessageCodec.Encode(message);
        bool toHost = targets == GlobalTargets.OnlyServer && BoltNetwork.isClient;
        var packet = toHost && Delivery.MustArrive(message.Type) ? _host.Link.WrapReliable(data, Now) : ReliableLink.WrapPlain(data);
        SendRaw(packet, targets);
    }

    public void SendTo(IMessage message, BoltConnection connection) => SendTo(MessageCodec.Encode(message), message.Type, connection);

    /// <summary>Host: an already encoded message to one client (one encoding serves every client).</summary>
    public void SendTo(byte[] encoded, MessageType type, BoltConnection connection)
    {
        var packet = Delivery.MustArrive(type) ? PeerOf(connection).Link.WrapReliable(encoded, Now) : ReliableLink.WrapPlain(encoded);
        SendRaw(packet, connection);
    }

    private void SendRaw(byte[] data, GlobalTargets targets)
    {
        var packet = NewPacket(4 + data.Length, targets);
        WritePayload(packet.Packet, data);
        Send(packet);
    }

    private void SendRaw(byte[] data, BoltConnection connection)
    {
        var packet = NewPacket(4 + data.Length, connection);
        WritePayload(packet.Packet, data);
        Send(packet);
    }

    /// <summary>Once a frame while a session runs: acknowledgements and repeats go out, messages held for a gap come due.</summary>
    public void Pump()
    {
        if (!BoltNetwork.isRunning) return;
        double now = Now;
        if (BoltNetwork.isClient) Pump(_host, now);
        else
            foreach (var p in Clients.Values.ToArray()) Pump(p, now);
    }

    private void Pump(Peer peer, double now)
    {
        Out.Clear();
        Due.Clear();
        peer.Link.Tick(now, Out, Due);
        foreach (var packet in Out)
        {
            try
            {
                if (peer.Connection == null) SendRaw(packet, GlobalTargets.OnlyServer);
                else SendRaw(packet, peer.Connection);
            }
            catch (Exception e)
            {
                RLog.Warning($"Champions of the Sons: resend failed: {e.Message}");
            }
        }
        if (Due.Count == 0) return;
        var conn = peer.Connection ?? BoltNetwork.server;
        foreach (var data in Due.ToArray()) Dispatch(data, conn);
    }

    public override void Read(UdpPacket packet, BoltConnection fromConnection)
    {
        byte[] raw;
        try
        {
            int length = packet.ReadInt();
            if (length < 1 || length > 64 * 1024) throw new PacketException($"Bad payload length {length}");
            raw = packet.ReadByteArray(length);
        }
        catch (Exception e)
        {
            RLog.Error($"Champions of the Sons: dropped malformed packet: {e.Message}");
            return;
        }
        var peer = BoltNetwork.isClient ? _host : PeerOf(fromConnection);
        var due = new List<byte[]>(1);
        peer.Link.Receive(raw, Now, due);
        foreach (var data in due) Dispatch(data, fromConnection);
    }

    private static void Dispatch(byte[] data, BoltConnection from)
    {
        IMessage message;
        try
        {
            message = MessageCodec.Decode(data);
        }
        catch (Exception e)
        {
            RLog.Error($"Champions of the Sons: dropped malformed message: {e.Message}");
            return;
        }
        foreach (var handler in _handlers)
        {
            try { handler(message, from); }
            catch (Exception e) { RLog.Error($"Champions of the Sons: a {message.Type} handler failed: {e}"); }
        }
    }

    private static void WritePayload(UdpPacket packet, byte[] data)
    {
        packet.WriteInt(data.Length);
        packet.WriteByteArray(data);
    }
}
