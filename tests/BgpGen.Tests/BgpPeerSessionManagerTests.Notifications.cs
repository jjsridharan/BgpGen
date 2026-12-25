using System.Net;
using System.Net.Sockets;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Time.Testing;

namespace BgpGen.Tests;

public sealed partial class BgpPeerSessionManagerTests
{
    /// <summary>
    /// The reader processes a withdrawal while replay is open, then a peer NOTIFICATION
    /// cancels the unfinished producer without sending a reply or a scheduled EOR.
    /// </summary>
    [Fact]
    public async Task PeerNotificationCancelsReplayAfterBidirectionalUpdates()
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var token = limit.Token;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
        using var listener = new BgpTcpListener(new IPEndPoint(IPAddress.Loopback, 0));
        var routes = Channel.CreateBounded<BgpUpdateMessage>(1);
        var received = new TaskCompletionSource<BgpIpv4Prefix>(TaskCreationOptions.RunContinuationsAsynchronously);
        var replay = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var logger = new FakeLogger<BgpPeerSessionManager>();
        var manager = new BgpPeerSessionManager(logger)
        {
            Passive = true,
            PeerName = "receiver",
            EndOfRib = new(0, null),
            OutboundUpdates = cancellation =>
            {
                replay.SetResult(cancellation);
                return routes.Reader.ReadAllAsync(cancellation);
            },
        };
        manager.Ipv4UpdateReceived += update =>
        {
            received.TrySetResult(update.Withdrawn.Single());
        };
        var run = manager.RunAsync(listener, new IPEndPoint(IPAddress.Loopback, 179),
            new BgpOpenMessage(64512, 0, 1, []), 64513, stop.Token);
        try
        {
            using var client = new TcpClient(AddressFamily.InterNetwork);
            await client.ConnectAsync(listener.LocalEndPoint, token);
            using var stream = client.GetStream();
            byte[] buffer = new byte[4096];
            await ConfirmInboundAsync(stream, buffer, 0, token);
            var session = await replay.Task.WaitAsync(token);
            byte[] announcement = Convert.FromHexString("00000012400101004002040201FC00400304C000020118CB0071");
            var update = BgpUpdateMessage.Read(announcement);
            await routes.Writer.WriteAsync(update, token);
            var header = await ExpectFrameAsync(stream, 2, buffer, token);
            Assert.Equal(announcement, buffer[19..header.Length]);

            await SendWithdrawalAsync(stream, buffer, token);
            Assert.Equal(new BgpIpv4Prefix(0xc6336400, 24), await received.Task.WaitAsync(token));
            await routes.Writer.WriteAsync(update, token);
            await ExpectFrameAsync(stream, 2, buffer, token);
            Assert.False(session.IsCancellationRequested);

            await SendCeaseAsync(stream, buffer, token);
            Assert.Null(await BgpMessageReader.ReadAsync(stream, buffer, token));
            Assert.True(session.IsCancellationRequested);
            Assert.Equal(BgpSessionState.Active, manager.InboundState);
            Assert.False(run.IsCompleted);
            var records = logger.Collector.GetSnapshot();
            var established = Assert.Single(records, record =>
            {
                return record.Id.Id == 200;
            });
            var sessionId = established.GetStructuredStateValue("SessionId");
            Assert.True(long.TryParse(sessionId, out long number) && number > 0);
            var notification = Assert.Single(records, record =>
            {
                return record.Id.Id == 300;
            });
            Assert.Equal(LogLevel.Warning, notification.Level);
            Assert.Equal("receiver", notification.GetStructuredStateValue("Peer"));
            Assert.Equal(sessionId, notification.GetStructuredStateValue("SessionId"));
            Assert.Equal("received", notification.GetStructuredStateValue("Direction"));
            Assert.Equal("6", notification.GetStructuredStateValue("ErrorCode"));
            Assert.Equal("2", notification.GetStructuredStateValue("ErrorSubcode"));
            Assert.DoesNotContain(records, record =>
            {
                return record.Id.Id == 400;
            });
        }
        finally
        {
            await stop.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            {
                return run.WaitAsync(token);
            });
        }
    }

    /// <summary>
    /// Backpressure must not prevent the reader or the hold timer from ending the session.
    /// The peer leaves all outbound UPDATEs unread until the manager releases the slot.
    /// </summary>
    /// <param name="expireHold">Expire the negotiated hold timer instead of sending a peer NOTIFICATION.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BackpressuredReplayStopsWithoutPeerReading(bool expireHold)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var token = limit.Token;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
        using var listener = new BgpTcpListener(new IPEndPoint(IPAddress.Loopback, 0));
        using var client = new TcpClient(AddressFamily.InterNetwork) { ReceiveBufferSize = 4096 };
        await client.ConnectAsync(listener.LocalEndPoint, token);
        using var socket = await listener.AcceptAsync(token);
        socket.SendBufferSize = 4096;
        var clock = new FakeTimeProvider();
        ushort hold = expireHold ? (ushort)9 : (ushort)0;
        const int frameCount = 1024;
        var routes = Channel.CreateBounded<BgpUpdateMessage>(frameCount);
        // Each withdrawal frame is 4,023 bytes. Reuse the payload to exceed both socket buffers.
        var prefixes = Enumerable.Range(0, 800).Select(i =>
        {
            return new BgpIpv4Prefix(0x0a000000u + (uint)i, 32);
        }).ToArray();
        var update = new BgpUpdateMessage(prefixes, [], []);
        for (int i = 0; i < frameCount; i++)
        {
            Assert.True(routes.Writer.TryWrite(update));
        }

        var manager = new BgpPeerSessionManager { Passive = true, OutboundUpdates = routes.Reader.ReadAllAsync };
        var received = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        manager.UpdateReceived += _ =>
        {
            received.TrySetResult();
        };
        var first = true;
        ValueTask<Socket> AcceptAsync(CancellationToken cancellation)
        {
            if (first)
            {
                first = false;
                return ValueTask.FromResult(socket);
            }

            return listener.AcceptAsync(cancellation);
        }

        var run = manager.RunPeerAsync(listener.LocalEndPoint, AcceptAsync, new IPEndPoint(IPAddress.Loopback, 179),
            new BgpOpenMessage(64512, hold, 1, []), 64513, stop.Token, clock);
        try
        {
            using var stream = client.GetStream();
            byte[] buffer = new byte[4096];
            await ConfirmInboundAsync(stream, buffer, hold, token);
            while (client.Available == 0 || socket.Poll(0, SelectMode.SelectWrite))
            {
                token.ThrowIfCancellationRequested();
                await Task.Yield();
            }

            // The reverse direction must still make progress without draining the outbound backlog.
            await SendWithdrawalAsync(stream, buffer, token);
            await received.Task.WaitAsync(token);
            Assert.InRange(routes.Reader.Count, 1, frameCount - 1);
            Assert.Equal(BgpSessionState.Established, manager.InboundState);
            if (expireHold)
            {
                clock.Advance(TimeSpan.FromSeconds(9));
            }
            else
            {
                await SendCeaseAsync(stream, buffer, token);
            }

            while (manager.InboundState != BgpSessionState.Active)
            {
                token.ThrowIfCancellationRequested();
                if (expireHold)
                {
                    // The terminal NOTIFICATION itself may also be blocked by the peer.
                    clock.Advance(TimeSpan.FromSeconds(1));
                }
                await Task.Yield();
            }

            Assert.True(routes.Reader.Count > 0);
            Assert.False(run.IsCompleted);
        }
        finally
        {
            await stop.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            {
                return run.WaitAsync(token);
            });
        }
    }

    /// <summary>
    /// Completes the scripted peer's OPEN and KEEPALIVE exchange.
    /// </summary>
    /// <param name="stream">Connected peer stream.</param>
    /// <param name="buffer">Reusable framing buffer.</param>
    /// <param name="hold">Peer hold time in seconds.</param>
    /// <param name="token">Test deadline.</param>
    private static async Task ConfirmInboundAsync(Stream stream, byte[] buffer, ushort hold, CancellationToken token)
    {
        await ExpectFrameAsync(stream, 1, buffer, token);
        await SendOpenAsync(stream, buffer, hold, token);
        await ExpectFrameAsync(stream, 4, buffer, token);
        await BgpMessageWriter.WriteAsync(stream, 4, buffer, 0, token);
    }

    /// <summary>
    /// Withdraws 198.51.100.0/24 from the scripted peer.
    /// </summary>
    /// <param name="stream">Connected peer stream.</param>
    /// <param name="buffer">Reusable framing buffer.</param>
    /// <param name="token">Test deadline.</param>
    private static ValueTask SendWithdrawalAsync(Stream stream, byte[] buffer, CancellationToken token)
    {
        Convert.FromHexString("000418C633640000").CopyTo(buffer, 19);
        return BgpMessageWriter.WriteAsync(stream, 2, buffer, 8, token);
    }

    /// <summary>
    /// Sends a Cease / Administrative Shutdown without closing the TCP connection.
    /// </summary>
    /// <param name="stream">Connected peer stream.</param>
    /// <param name="buffer">Reusable framing buffer.</param>
    /// <param name="token">Test deadline.</param>
    private static ValueTask SendCeaseAsync(Stream stream, byte[] buffer, CancellationToken token)
    {
        buffer[19] = 6;
        buffer[20] = 2;
        return BgpMessageWriter.WriteAsync(stream, 3, buffer, 2, token);
    }
}
