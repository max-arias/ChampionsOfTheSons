namespace ChampionsOfTheSons.Core.Networking;

/// <summary>
/// COS-227: delivery for one peer over a transport that sends each packet once and may lose, repeat or reorder it (the mod's
/// packets are single datagrams). A message that must arrive is numbered and kept until the peer acknowledges it, sent again
/// every <see cref="ResendSeconds"/> up to <see cref="MaxTries"/> times; the receiver drops repeats and hands messages over in
/// the order they were sent. Messages that are repeated anyway (positions, health) go out plain, with no bookkeeping.
/// One link per peer; not thread safe. Time is a caller-supplied clock in seconds.
/// </summary>
public sealed class ReliableLink
{
    public const byte Plain = 0xF0, Reliable = 0xF1, Ack = 0xF2;
    public const double ResendSeconds = 0.3;
    public const int MaxTries = 10;
    /// <summary>How long the receiver waits for a missing message before it gives the later ones out (the sender stops
    /// trying after <see cref="ResendSeconds"/> × <see cref="MaxTries"/>).</summary>
    public const double GapSeconds = 4;
    /// <summary>Acknowledgements per packet; more wait for the next one.</summary>
    private const int MaxAcks = 64;
    /// <summary>Out-of-order messages held for a gap; beyond this the gap is given up at once.</summary>
    private const int MaxHeld = 256;

    private sealed class Sent
    {
        public byte[] Packet = Array.Empty<byte>();
        public double At;
        public int Tries;
    }

    private uint _nextSeq = 1;
    private readonly Dictionary<uint, Sent> _unacked = new();
    private uint _expected = 1;
    private readonly SortedDictionary<uint, byte[]> _held = new();
    private double _gapSince = -1;
    private readonly List<uint> _acks = new();

    /// <summary>Messages given up on after <see cref="MaxTries"/> sends (the peer is gone or the line is dead).</summary>
    public int Lost { get; private set; }

    /// <summary>Messages sent again so far.</summary>
    public int Resent { get; private set; }

    public int Unacked => _unacked.Count;

    /// <summary>A message that needs no delivery guarantee, as a packet.</summary>
    public static byte[] WrapPlain(byte[] message)
    {
        var packet = new byte[message.Length + 1];
        packet[0] = Plain;
        Buffer.BlockCopy(message, 0, packet, 1, message.Length);
        return packet;
    }

    /// <summary>A message that must arrive, as a packet; it is kept and sent again by <see cref="Tick"/> until acknowledged.</summary>
    public byte[] WrapReliable(byte[] message, double now)
    {
        uint seq = _nextSeq++;
        var packet = new byte[message.Length + 5];
        packet[0] = Reliable;
        WriteUInt(packet, 1, seq);
        Buffer.BlockCopy(message, 0, packet, 5, message.Length);
        _unacked[seq] = new Sent { Packet = packet, At = now, Tries = 1 };
        return packet;
    }

    /// <summary>
    /// Takes a packet from the peer and adds the messages that are now due to <paramref name="deliver"/>, in sending order:
    /// none for an acknowledgement, a repeat, or a message that came ahead of an earlier one; several when a missing one
    /// arrives. A packet without the link's marker byte is a bare message (an older build) and is handed over as it is.
    /// </summary>
    public void Receive(byte[] packet, double now, List<byte[]> deliver)
    {
        if (packet.Length == 0) return;
        switch (packet[0])
        {
            case Plain:
                deliver.Add(Slice(packet, 1));
                return;
            case Ack:
                if (packet.Length < 2) return;
                int count = packet[1];
                if (packet.Length < 2 + count * 4) return;
                for (int i = 0; i < count; i++) _unacked.Remove(ReadUInt(packet, 2 + i * 4));
                return;
            case Reliable:
                if (packet.Length < 5) return;
                uint seq = ReadUInt(packet, 1);
                _acks.Add(seq); // repeats too: the first acknowledgement may be the packet that was lost
                if (seq < _expected || _held.ContainsKey(seq)) return;
                _held[seq] = Slice(packet, 5);
                if (_held.Count > MaxHeld) SkipGap();
                Release(now, deliver);
                return;
            default:
                deliver.Add(packet);
                return;
        }
    }

    /// <summary>Call regularly (every frame is fine): adds the packets to send now to <paramref name="send"/> (acknowledgements,
    /// repeats of unacknowledged messages) and any held messages whose gap timed out to <paramref name="deliver"/>.</summary>
    public void Tick(double now, List<byte[]> send, List<byte[]> deliver)
    {
        while (_acks.Count > 0)
        {
            int n = Math.Min(_acks.Count, MaxAcks);
            var packet = new byte[2 + n * 4];
            packet[0] = Ack;
            packet[1] = (byte)n;
            for (int i = 0; i < n; i++) WriteUInt(packet, 2 + i * 4, _acks[i]);
            _acks.RemoveRange(0, n);
            send.Add(packet);
        }

        if (_unacked.Count > 0)
        {
            List<uint>? dead = null;
            foreach (var (seq, s) in _unacked)
            {
                if (now - s.At < ResendSeconds) continue;
                if (s.Tries >= MaxTries)
                {
                    (dead ??= new List<uint>()).Add(seq);
                    continue;
                }
                s.At = now;
                s.Tries++;
                Resent++;
                send.Add(s.Packet);
            }
            if (dead != null)
                foreach (uint seq in dead)
                {
                    _unacked.Remove(seq);
                    Lost++;
                }
        }

        if (_held.Count > 0 && _gapSince >= 0 && now - _gapSince >= GapSeconds)
        {
            SkipGap();
            Release(now, deliver);
        }
    }

    private void Release(double now, List<byte[]> deliver)
    {
        bool moved = false;
        while (_held.Remove(_expected, out var message))
        {
            deliver.Add(message);
            _expected++;
            moved = true;
        }
        // The wait is per missing message: once the line moves on, a later gap gets its own full wait.
        _gapSince = _held.Count > 0 ? (_gapSince < 0 || moved ? now : _gapSince) : -1;
    }

    /// <summary>The missing message is not coming: go on from the earliest one held.</summary>
    private void SkipGap()
    {
        foreach (uint first in _held.Keys)
        {
            _expected = first;
            break;
        }
        _gapSince = -1;
    }

    private static byte[] Slice(byte[] source, int from)
    {
        var part = new byte[source.Length - from];
        Buffer.BlockCopy(source, from, part, 0, part.Length);
        return part;
    }

    private static void WriteUInt(byte[] b, int at, uint v)
    {
        b[at] = (byte)v;
        b[at + 1] = (byte)(v >> 8);
        b[at + 2] = (byte)(v >> 16);
        b[at + 3] = (byte)(v >> 24);
    }

    private static uint ReadUInt(byte[] b, int at) => (uint)(b[at] | (b[at + 1] << 8) | (b[at + 2] << 16) | (b[at + 3] << 24));
}

/// <summary>Which messages go out with a delivery guarantee (COS-227), and how a cast's visuals are cut to packet size.</summary>
public static class Delivery
{
    /// <summary>Largest message the mod sends in one packet: well under a datagram that crosses the internet whole.</summary>
    public const int MaxMessageBytes = 900;

    /// <summary>Shapes per message that keep it under <see cref="MaxMessageBytes"/> (a shape is 63 bytes at most).</summary>
    public const int ShapesPerMessage = 12;

    /// <summary>
    /// False for state that is sent again anyway (a lost one is replaced by the next): positions, health, held weapon,
    /// player info, damage numbers, pushes, the handshake's own retries. Everything else happens once and must arrive.
    /// </summary>
    public static bool MustArrive(MessageType type) => type switch
    {
        MessageType.Hello or MessageType.WorldSettings or MessageType.EnemyHealth or MessageType.PlayerPos or
            MessageType.DamageShown or MessageType.EnemyPush or MessageType.PlayerInfo or MessageType.HeldWeapon or
            MessageType.PlayerStateNet or MessageType.PickupRequest => false,
        _ => true,
    };

    /// <summary>A cast's shapes in order, cut into parts of at most <see cref="ShapesPerMessage"/> (one empty part for none).</summary>
    public static List<List<FxShape>> Parts(IReadOnlyList<FxShape> shapes)
    {
        var parts = new List<List<FxShape>>();
        for (int i = 0; i < shapes.Count; i += ShapesPerMessage)
        {
            var part = new List<FxShape>(Math.Min(ShapesPerMessage, shapes.Count - i));
            for (int j = i; j < shapes.Count && j < i + ShapesPerMessage; j++) part.Add(shapes[j]);
            parts.Add(part);
        }
        if (parts.Count == 0) parts.Add(new List<FxShape>());
        return parts;
    }
}
