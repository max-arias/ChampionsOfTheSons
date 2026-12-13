using ChampionsOfTheSons.Core.Networking;

namespace ChampionsOfTheSons.Core.Tests;

public class ReliableLinkTests
{
    private static byte[] Msg(int n) => new[] { (byte)n, (byte)(n >> 8), (byte)7 };

    private static int Id(byte[] m) => m[0] | (m[1] << 8);

    /// <summary>Two linked ends over a line that drops, repeats and reorders packets by a seeded rule.</summary>
    private sealed class Line
    {
        public readonly ReliableLink A = new(), B = new();
        public readonly List<int> GotB = new();
        private readonly Random _rng;
        private readonly double _loss, _dup;
        private readonly List<(byte[] Packet, bool ToB)> _wire = new();

        public Line(int seed, double loss, double dup)
        {
            _rng = new Random(seed);
            _loss = loss;
            _dup = dup;
        }

        public void SendFromA(int n, double now) => Put(A.WrapReliable(Msg(n), now), toB: true);

        private void Put(byte[] packet, bool toB)
        {
            if (_rng.NextDouble() < _loss) return;
            _wire.Add((packet, toB));
            if (_rng.NextDouble() < _dup) _wire.Add((packet, toB));
        }

        public void Step(double now)
        {
            // Deliver what is on the wire in a shuffled order.
            var batch = _wire.OrderBy(_ => _rng.Next()).ToList();
            _wire.Clear();
            var due = new List<byte[]>();
            foreach (var (packet, toB) in batch)
            {
                if (toB) B.Receive(packet, now, due);
                else A.Receive(packet, now, new List<byte[]>());
            }
            var send = new List<byte[]>();
            B.Tick(now, send, due);
            foreach (var p in send) Put(p, toB: false);
            send.Clear();
            A.Tick(now, send, new List<byte[]>());
            foreach (var p in send) Put(p, toB: true);
            GotB.AddRange(due.Select(Id));
        }
    }

    [Theory]
    [InlineData(1, 0.0, 0.0)]
    [InlineData(2, 0.3, 0.0)]
    [InlineData(3, 0.3, 0.3)]
    [InlineData(4, 0.5, 0.2)]
    public void Every_message_arrives_once_and_in_order_over_a_lossy_line(int seed, double loss, double dup)
    {
        var line = new Line(seed, loss, dup);
        double now = 0;
        for (int n = 0; n < 200; n++)
        {
            line.SendFromA(n, now);
            now += 0.02;
            line.Step(now);
        }
        // Let the repeats run out.
        for (int i = 0; i < 400 && line.A.Unacked > 0; i++)
        {
            now += 0.05;
            line.Step(now);
        }
        Assert.Equal(Enumerable.Range(0, 200).Where(n => line.GotB.Contains(n)), line.GotB); // in order, no repeats
        Assert.True(line.GotB.Count >= 200 - line.A.Lost, $"got {line.GotB.Count}, lost {line.A.Lost}");
        if (loss <= 0.3) Assert.Equal(200, line.GotB.Count);
        if (loss > 0) Assert.True(line.A.Resent > 0);
        Assert.Equal(0, line.A.Unacked);
    }

    [Fact]
    public void A_message_that_never_arrives_does_not_hold_the_later_ones_forever()
    {
        var a = new ReliableLink();
        var b = new ReliableLink();
        a.WrapReliable(Msg(1), 0); // lost for good
        var second = a.WrapReliable(Msg(2), 0);
        var due = new List<byte[]>();
        b.Receive(second, 0, due);
        Assert.Empty(due); // waits for the first
        b.Tick(ReliableLink.GapSeconds - 0.1, new List<byte[]>(), due);
        Assert.Empty(due);
        b.Tick(ReliableLink.GapSeconds + 0.1, new List<byte[]>(), due);
        Assert.Equal(2, Id(Assert.Single(due)));
    }

    [Fact]
    public void The_sender_gives_up_after_its_tries_and_counts_the_loss()
    {
        var a = new ReliableLink();
        a.WrapReliable(Msg(1), 0);
        var send = new List<byte[]>();
        for (double now = 0; now < ReliableLink.ResendSeconds * (ReliableLink.MaxTries + 2); now += 0.05)
            a.Tick(now, send, new List<byte[]>());
        Assert.Equal(ReliableLink.MaxTries - 1, send.Count); // the first send was the caller's
        Assert.Equal(1, a.Lost);
        Assert.Equal(0, a.Unacked);
    }

    [Fact]
    public void Plain_and_bare_messages_pass_straight_through()
    {
        var b = new ReliableLink();
        var due = new List<byte[]>();
        b.Receive(ReliableLink.WrapPlain(Msg(5)), 0, due);
        b.Receive(MessageCodec.Encode(new Hello(1, "0.1.0")), 0, due); // an older build sends the bare message
        Assert.Equal(5, Id(due[0]));
        Assert.IsType<Hello>(MessageCodec.Decode(due[1]));
    }

    [Fact]
    public void A_cast_cut_into_parts_keeps_every_shape_in_order_and_each_part_fits_a_packet()
    {
        var shapes = Enumerable.Range(0, MessageCodec.MaxShapes)
            .Select(i => new FxShape(FxKind.Sphere, 255, new Vec3(i, -1e6f, 1e6f), 9, 9, 0xFFFFFF, 600, true, new Vec3(1, 2, 3), new Vec3(4, 5, 6), ulong.MaxValue))
            .ToList();
        var parts = Delivery.Parts(shapes);
        Assert.Equal(shapes, parts.SelectMany(p => p));
        foreach (var part in parts)
        {
            Assert.True(MessageCodec.Encode(new SpellCast(uint.MaxValue, "spell.some_long_spell_identifier", default, default, ulong.MaxValue, SpellCastMode.Cast, uint.MaxValue, part)).Length <= Delivery.MaxMessageBytes);
            Assert.True(MessageCodec.Encode(new SpellFxEvent(uint.MaxValue, uint.MaxValue, new byte[MessageCodec.MaxShapes], default, part)).Length <= Delivery.MaxMessageBytes);
        }
        Assert.Single(Delivery.Parts(Array.Empty<FxShape>())); // a cast with no visuals is still one message
    }
}
