using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;

namespace BgpGen.Benchmarks;

/// <summary>
/// A single loopback peer. The receiver verifies decoded routes, not sender log messages.
/// </summary>
internal sealed class Receiver : IDisposable
{
    /// <summary>
    /// Unprivileged listener on a distinct loopback address for inbound peer dispatch.
    /// </summary>
    private readonly TcpListener listener;

    /// <summary>
    /// One reader owns the frame buffer throughout the session.
    /// </summary>
    private readonly byte[] buffer = new byte[4096];

    /// <summary>
    /// Established connection retained for the live withdrawal and announcement.
    /// </summary>
    private TcpClient? client;

    /// <summary>
    /// Opens a private loopback endpoint before the measurement starts.
    /// </summary>
    /// <param name="index">Zero-based peer number.</param>
    /// <param name="dataset">Expected dataset number.</param>
    internal Receiver(int index, int dataset)
    {
        Dataset = dataset;
        Name = $"peer-{index}";
        RouterId = IPAddress.Parse($"192.0.2.{index + 1}");
        listener = new TcpListener(IPAddress.Parse($"127.0.0.{index + 2}"), 0);
        listener.Start();
    }

    /// <summary>
    /// Gets the sender's configured peer name.
    /// </summary>
    internal string Name { get; }

    /// <summary>
    /// Gets the expected router ID for this session.
    /// </summary>
    internal IPAddress RouterId { get; }

    /// <summary>
    /// Gets the dataset index encoded in both address families.
    /// </summary>
    internal int Dataset { get; }

    /// <summary>
    /// Gets the dynamically assigned TCP endpoint.
    /// </summary>
    internal IPEndPoint Endpoint => (IPEndPoint)listener.LocalEndpoint;

    /// <summary>
    /// Completes OPEN and KEEPALIVE and checks every ordered prefix through both End-of-RIB markers.
    /// </summary>
    /// <param name="start">Common sender launch timestamp.</param>
    /// <param name="expected">Announcements expected per address family.</param>
    /// <param name="token">Trial deadline.</param>
    /// <returns>Times from launch and number of non-marker UPDATEs.</returns>
    internal async Task<(double HandshakeMs, double DeliveryMs, int Frames)> ReceiveAsync(long start, int expected, CancellationToken token)
    {
        client = await listener.AcceptTcpClientAsync(token);
        client.NoDelay = true;
        var open = new BgpOpenMessage(64513, 0, 0xcb007101, [new BgpCapability(1, new byte[] { 0, 2, 0, 1 })]);
        var remote = await BgpHandshake.EstablishAsync(client.GetStream(), open, 64512, token);
        double handshake = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        if (remote.Identifier != BinaryPrimitives.ReadUInt32BigEndian(RouterId.GetAddressBytes()) ||
            !BgpIpv6Unicast.Negotiated(open, remote))
        {
            throw new InvalidDataException($"{Name}: unexpected identity or missing IPv6 negotiation.");
        }

        int v4 = 0, v6 = 0, frames = 0;
        while (true)
        {
            var payload = await ReadUpdateAsync(token);
            if (payload.Span.SequenceEqual((ReadOnlySpan<byte>)[0, 0, 0, 0]))
            {
                if (v4 != expected || v6 != expected)
                {
                    throw new InvalidDataException($"{Name}: received {v4} IPv4 and {v6} IPv6, expected {expected} each.");
                }
                break;
            }

            var update = BgpUpdateMessage.Read(payload);
            if (update.Withdrawn.Count != 0)
            {
                throw new InvalidDataException($"{Name}: unexpected initial withdrawal.");
            }

            int previous = v4 + v6;
            foreach (var prefix in update.Announced)
            {
                if (v4 >= expected || prefix != new BgpIpv4Prefix(FirstAddress + (uint)v4, 32))
                {
                    throw new InvalidDataException($"{Name}: unexpected IPv4 prefix at index {v4}.");
                }
                v4++;
            }
            foreach (var attribute in update.Attributes)
            {
                if (attribute.Type == BgpPathAttributeType.MpReach)
                {
                    foreach (var prefix in BgpIpv6Unicast.Decode(attribute).Prefixes)
                    {
                        if (v6 >= expected || !MatchesIpv6(prefix, v6))
                        {
                            throw new InvalidDataException($"{Name}: unexpected IPv6 prefix at index {v6}.");
                        }
                        v6++;
                    }
                }
            }
            if (v4 + v6 == previous)
            {
                throw new InvalidDataException($"{Name}: empty or unexpected UPDATE before IPv4 EOR.");
            }
            frames++;
        }
        var marker = await ReadUpdateAsync(token);
        if (!marker.Span.SequenceEqual(Convert.FromHexString("00000006800F03000201")))
        {
            throw new InvalidDataException($"{Name}: expected IPv6 EOR after IPv4 EOR.");
        }
        return (handshake, Stopwatch.GetElapsedTime(start).TotalMilliseconds, frames);
    }

    /// <summary>
    /// Gets the first announced address in the peer's IPv4 range.
    /// </summary>
    private uint FirstAddress => 0x0a000000u + ((uint)Dataset << 16);

    /// <summary>
    /// Checks the fixed IPv6 dataset prefix and the sequential host index without reparsing strings.
    /// </summary>
    /// <param name="prefix">Decoded network.</param>
    /// <param name="index">Expected host number.</param>
    /// <returns>Whether this is exactly the planned host route.</returns>
    private bool MatchesIpv6(IPNetwork prefix, int index)
    {
        Span<byte> bytes = stackalloc byte[16];
        return prefix.PrefixLength == 128 && prefix.BaseAddress.TryWriteBytes(bytes, out int length) && length == 16 &&
            BinaryPrimitives.ReadUInt64BigEndian(bytes) == (0x20010db800000000UL | ((ulong)Dataset << 16)) &&
            BinaryPrimitives.ReadUInt64BigEndian(bytes[8..]) == (ulong)index;
    }

    /// <summary>
    /// Builds a live command targeting the first IPv4 prefix on this exact session.
    /// </summary>
    /// <param name="session">Opaque sender session string.</param>
    /// <param name="announce">Restore rather than withdraw the prefix.</param>
    /// <returns>One JSON line without a terminator.</returns>
    internal string Command(string session, bool announce)
    {
        var prefix = $"10.{Dataset}.0.0/32";
        return announce
            ? JsonSerializer.Serialize(new { id = Name, session, op = "announce", prefix, nextHop = "192.0.2.1", asPath = new[] { 64512 }, origin = "igp" })
            : JsonSerializer.Serialize(new { id = Name, session, op = "withdraw", prefix });
    }

    /// <summary>
    /// Requires exactly one change of the expected kind on the original socket.
    /// </summary>
    /// <param name="announce">Whether to expect a reannouncement.</param>
    /// <param name="token">Trial deadline.</param>
    /// <returns>The verification operation.</returns>
    internal async Task VerifyChangeAsync(bool announce, CancellationToken token)
    {
        var update = BgpUpdateMessage.Read(await ReadUpdateAsync(token));
        var changed = announce ? update.Announced : update.Withdrawn;
        if (update.Announced.Count + update.Withdrawn.Count != 1 || changed.Count != 1 ||
            changed[0] != new BgpIpv4Prefix(FirstAddress, 32))
        {
            throw new InvalidDataException($"{Name}: unexpected live change.");
        }
    }

    /// <summary>
    /// Reads a complete UPDATE into the peer's reusable buffer.
    /// </summary>
    /// <param name="token">Trial deadline.</param>
    /// <returns>Payload valid until the next read.</returns>
    private async Task<ReadOnlyMemory<byte>> ReadUpdateAsync(CancellationToken token)
    {
        var stream = client?.GetStream() ?? throw new InvalidOperationException("Peer is not connected.");
        var header = await BgpMessageReader.ReadAsync(stream, buffer, token) ??
            throw new EndOfStreamException($"{Name}: premature disconnect.");
        if (header.Type != 2)
        {
            throw new InvalidDataException($"{Name}: expected UPDATE but received type {header.Type}.");
        }
        return buffer.AsMemory(BgpMessageHeader.Size, header.Length - BgpMessageHeader.Size);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        client?.Dispose();
        listener.Dispose();
    }
}
