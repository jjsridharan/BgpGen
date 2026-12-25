using System.Globalization;
using System.Net;
using System.Net.Sockets;
using BgpGen.Logging;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace BgpGen;

/// <summary>
/// Maintains one session to a configured peer, independently accepting and initiating TCP connections.
/// </summary>
public sealed class BgpPeerSessionManager
{
    /// <summary>
    /// Last ID allocated across all peers in this process. Failed handshakes do not consume IDs.
    /// </summary>
    private static long lastSessionId;

    /// <summary>
    /// Receives structured diagnostics for this peer without relying on process-wide listeners.
    /// </summary>
    private readonly ILogger<BgpPeerSessionManager> logger;

    /// <summary>
    /// Creates a peer manager with operational logging disabled.
    /// </summary>
    public BgpPeerSessionManager()
        : this(NullLogger<BgpPeerSessionManager>.Instance)
    {
    }

    /// <summary>
    /// Creates a peer manager with caller-provided diagnostics.
    /// </summary>
    /// <param name="logger">Logger owned by the caller.</param>
    public BgpPeerSessionManager(ILogger<BgpPeerSessionManager> logger)
    {
        this.logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <summary>
    /// Protects selection, promotion and cleanup for this peer, never network I/O.
    /// </summary>
    private readonly object gate = new();

    /// <summary>
    /// Selected OpenConfirm or Established candidate.
    /// </summary>
    private Candidate? selected;

    /// <summary>
    /// Progress of the single inbound slot, independent of the outbound attempt.
    /// </summary>
    private readonly ConnectionProgress inboundProgress = new();

    /// <summary>
    /// Progress of the single outbound slot; remains Idle in passive mode.
    /// </summary>
    private readonly ConnectionProgress outboundProgress = new();

    /// <summary>
    /// Gets the inbound connection phase, or Active while listening without an inbound candidate.
    /// </summary>
    public BgpSessionState InboundState => inboundProgress.State;

    /// <summary>
    /// Gets the outbound connection phase, including Connect while dialing and Active while waiting to retry.
    /// </summary>
    public BgpSessionState OutboundState => outboundProgress.State;

    /// <summary>
    /// Prevents concurrent supervisors from sharing selection state.
    /// </summary>
    private int running;

    /// <summary>
    /// When true, only accept connections from the configured peer; never initiate or retry outbound TCP.
    /// </summary>
    public bool Passive { get; init; }

    /// <summary>
    /// Optional CLI command source; enabled only after a successful initial load.
    /// </summary>
    internal BgpLiveCommands? LiveCommands { get; init; }

    /// <summary>
    /// Configured name included in CLI readiness events.
    /// </summary>
    internal string? PeerName { get; init; }

    /// <summary>
    /// Optional automatic EOR schedule for each session's initial load; disabled by default.
    /// </summary>
    public BgpEndOfRib? EndOfRib { get; init; }

    /// <summary>
    /// Reports an inbound End-of-RIB marker independently of route dump subscriptions.
    /// </summary>
    public event Action<BgpAfi>? EndOfRibReceived;

    /// <summary>
    /// Reports the remote OPEN and whether we initiated the selected TCP connection.
    /// </summary>
    public event Action<BgpOpenMessage, bool>? Established;

    /// <summary>
    /// Reports UPDATE payloads synchronously. Copy the payload before retaining it.
    /// </summary>
    public event Action<ReadOnlyMemory<byte>>? UpdateReceived;

    /// <summary>
    /// Supplies outbound IPv4 updates for each newly established session. A finite source leaves
    /// the session connected after its last update. Producers must honor session cancellation.
    /// </summary>
    public Func<CancellationToken, IAsyncEnumerable<BgpUpdateMessage>>? OutboundUpdates { get; init; }

    /// <summary>
    /// Outbound source that batches for the ADD-PATH send modes negotiated on each connection.
    /// Use instead of OutboundUpdates when encoding multiprotocol routes with path IDs.
    /// </summary>
    public Func<BgpAddPathFamilies, CancellationToken, IAsyncEnumerable<BgpUpdateMessage>>? SessionUpdates { get; init; }

    /// <summary>
    /// Reports decoded IPv4 updates synchronously. Attribute values borrow the receive buffer
    /// and must be copied if retained after the callback returns.
    /// </summary>
    public event Action<BgpUpdateMessage>? Ipv4UpdateReceived;

    /// <summary>
    /// Observes decoded UPDATEs including negotiated multiprotocol routes. Attribute bytes borrow the receive buffer.
    /// </summary>
    public event Action<BgpUpdateMessage>? DecodedUpdateReceived;

    /// <summary>
    /// Runs until canceled. The manager owns the listener for this run and closes it on exit.
    /// </summary>
    /// <param name="listener">Bound local endpoint; its address is also used for outbound connections.</param>
    /// <param name="peerEndpoint">Address allowed inbound and endpoint used outbound.</param>
    /// <param name="localOpen">Local identity and advertised capabilities.</param>
    /// <param name="peerAs">Expected remote AS number.</param>
    /// <param name="cancellationToken">Stops accepting, connecting, retrying and established sessions.</param>
    /// <param name="clock">Clock for retry, OPEN exchange, keepalive and hold deadlines.</param>
    /// <param name="retryInterval">Delay between outbound attempts.</param>
    public async Task RunAsync(BgpTcpListener listener, IPEndPoint peerEndpoint, BgpOpenMessage localOpen,
        ushort peerAs, CancellationToken cancellationToken, TimeProvider? clock = null, TimeSpan? retryInterval = null)
    {
        ArgumentNullException.ThrowIfNull(listener);
        using (listener)
        {
            await RunPeerAsync(listener.LocalEndPoint, listener.AcceptAsync, peerEndpoint, localOpen, peerAs, cancellationToken, clock, retryInterval);
        }
    }

    /// <summary>
    /// Runs one peer using either a dedicated listener or a host-dispatched inbound socket stream.
    /// </summary>
    /// <param name="localEndpoint">Bound endpoint for outbound address selection.</param>
    /// <param name="acceptSocket">Accepts sockets for this peer only.</param>
    /// <param name="peerEndpoint">Configured remote endpoint.</param>
    /// <param name="localOpen">Local identity and capabilities.</param>
    /// <param name="peerAs">Expected remote AS.</param>
    /// <param name="cancellationToken">Stops this manager.</param>
    /// <param name="clock">Protocol clock.</param>
    /// <param name="retryInterval">Outbound retry delay.</param>
    internal async Task RunPeerAsync(IPEndPoint localEndpoint, Func<CancellationToken, ValueTask<Socket>> acceptSocket,
        IPEndPoint peerEndpoint, BgpOpenMessage localOpen, ushort peerAs, CancellationToken cancellationToken,
        TimeProvider? clock = null, TimeSpan? retryInterval = null)
    {
        ArgumentNullException.ThrowIfNull(peerEndpoint);
        ArgumentNullException.ThrowIfNull(localOpen);
        EndOfRib?.Validate();
        if (OutboundUpdates is not null && SessionUpdates is not null)
        {
            throw new ArgumentException("Configure only one outbound UPDATE source.");
        }
        if (localEndpoint.AddressFamily != peerEndpoint.AddressFamily)
        {
            throw new ArgumentException("Local and peer endpoints must use the same address family.", nameof(peerEndpoint));
        }

        var retry = retryInterval ?? TimeSpan.FromSeconds(5);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(retry, TimeSpan.Zero);
        if (Interlocked.Exchange(ref running, 1) != 0)
        {
            throw new InvalidOperationException("The peer manager is already running.");
        }

        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        string peerName = PeerName ?? peerEndpoint.Address.ToString();
        bool inboundOccupied = false;
        clock ??= TimeProvider.System;
        try
        {
            Task accept = AcceptLoopAsync();
            if (Passive)
            {
                await accept;
                return;
            }

            Task dial = DialLoopAsync();
            await Task.WhenAny(accept, dial);
            await lifetime.CancelAsync();
            await Task.WhenAll(accept, dial);
        }
        finally
        {
            inboundProgress.State = BgpSessionState.Idle;
            outboundProgress.State = BgpSessionState.Idle;
            Volatile.Write(ref running, 0);
        }

        async Task AcceptLoopAsync()
        {
            inboundProgress.State = BgpSessionState.Active;
            Task inbound = Task.CompletedTask;
            try
            {
                while (true)
                {
                    var socket = await acceptSocket(lifetime.Token);
                    if (Volatile.Read(ref inboundOccupied) || !((IPEndPoint)socket.RemoteEndPoint!).Address.Equals(peerEndpoint.Address))
                    {
                        socket.Dispose();
                        continue;
                    }

                    try
                    {
                        // A peer can observe TCP close before the previous task finishes disposing its resources.
                        await inbound;
                        lifetime.Token.ThrowIfCancellationRequested();
                    }
                    catch
                    {
                        socket.Dispose();
                        throw;
                    }

                    inbound = RunCandidateAsync(socket, false);
                }
            }
            finally
            {
                await lifetime.CancelAsync();
                await inbound;
            }
        }

        async Task DialLoopAsync()
        {
            while (true)
            {
                bool dial;
                lock (gate)
                {
                    dial = selected is null;
                }

                if (dial)
                {
                    using var socket = new Socket(peerEndpoint.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
                    socket.Bind(new IPEndPoint(localEndpoint.Address, 0));
                    try
                    {
                        using (var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30), clock))
                        using (var connect = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token, deadline.Token))
                        {
                            outboundProgress.State = BgpSessionState.Connect;
                            BgpLog.Connecting(logger, peerName, peerEndpoint);
                            await socket.ConnectAsync(peerEndpoint, connect.Token);
                        }
                    }
                    catch (OperationCanceledException) when (!lifetime.IsCancellationRequested)
                    {
                        BgpLog.ConnectionFailed(logger, peerName, peerEndpoint, "TCP connect timed out");
                    }
                    catch (SocketException ex)
                    {
                        BgpLog.ConnectionFailed(logger, peerName, peerEndpoint, ex.Message);
                    }

                    if (socket.Connected)
                    {
                        await RunCandidateAsync(socket, true);
                    }
                }

                outboundProgress.State = dial ? BgpSessionState.Active : BgpSessionState.Idle;
                if (dial && !lifetime.IsCancellationRequested)
                {
                    BgpLog.Retry(logger, peerName, retry);
                }
                await Task.Delay(retry, clock, lifetime.Token);
            }
        }

        async Task RunCandidateAsync(Socket socket, bool outbound)
        {
            using var stream = new NetworkStream(socket, ownsSocket: true);
            using var lost = new CancellationTokenSource();
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token, lost.Token);
            var progress = outbound ? outboundProgress : inboundProgress;
            var candidate = new Candidate(outbound, lost, progress);
            string sessionId = "-";
            try
            {
                // The accept loop starts only one inbound candidate, which claims the slot before its first await.
                if (!outbound)
                {
                    Volatile.Write(ref inboundOccupied, true);
                }

                using var openDeadline = new CancellationTokenSource(TimeSpan.FromMinutes(4), clock);
                using var opening = CancellationTokenSource.CreateLinkedTokenSource(stop.Token, openDeadline.Token);
                var peer = await BgpHandshake.ExchangeOpenAsync(stream, localOpen, peerAs, opening.Token, () =>
                {
                    progress.State = BgpSessionState.OpenSent;
                }, notification =>
                {
                    BgpLog.Notification(logger, peerName, sessionId, "sent", notification.ErrorCode, notification.ErrorSubcode);
                });
                var addPath = BgpAddPath.Negotiate(localOpen, peer);
                lock (gate)
                {
                    // For equal identifiers on external peering, the higher AS acts as the higher identifier.
                    bool preferOutbound = localOpen.Identifier != peer.Identifier
                        ? localOpen.Identifier > peer.Identifier : localOpen.MyAs > peer.MyAs;
                    if (selected is null || (selected.Progress.State != BgpSessionState.Established && outbound == preferOutbound && selected.Outbound != outbound))
                    {
                        selected?.Lost.Cancel();
                        selected = candidate;
                        progress.State = BgpSessionState.OpenConfirm;
                    }
                    else
                    {
                        lost.Cancel();
                    }
                }

                opening.Token.ThrowIfCancellationRequested();
                ushort hold = Math.Min(localOpen.HoldTime, peer.HoldTime);
                using var confirmDeadline = new CancellationTokenSource(
                    hold == 0 ? Timeout.InfiniteTimeSpan : TimeSpan.FromSeconds(hold), clock);
                using var confirmation = CancellationTokenSource.CreateLinkedTokenSource(stop.Token, confirmDeadline.Token);
                try
                {
                    await BgpHandshake.ConfirmAsync(stream, confirmation.Token);
                }
                catch (OperationCanceledException) when (confirmDeadline.IsCancellationRequested && !stop.IsCancellationRequested)
                {
                    BgpLog.HoldExpired(logger, peerName, sessionId, BgpSessionState.OpenConfirm);
                    await SendNotificationAsync(stream, peerName, sessionId, BgpNotificationMessage.HoldTimerExpired, clock, stop.Token);
                    return;
                }
                lock (gate)
                {
                    stop.Token.ThrowIfCancellationRequested();
                    // Assign at establishment, not when initial advertisements finish or commands become ready.
                    sessionId = Interlocked.Increment(ref lastSessionId).ToString(CultureInfo.InvariantCulture);
                    progress.State = BgpSessionState.Established;
                }

                var capabilities = BgpMpCapabilities.Negotiate(localOpen, peer);
                BgpLog.SessionEstablished(logger, peerName, sessionId, peerEndpoint.Address, peer.MyAs, outbound ? "outbound" : "inbound", hold);
                BgpLog.Capabilities(logger, peerName, sessionId, capabilities.Ipv4, capabilities.Ipv6,
                    capabilities.SendExtended, capabilities.ReceiveExtended, addPath.Send, addPath.Receive);
                await RunEstablishedAsync(stream, peerName, sessionId, peer, outbound, hold, capabilities, addPath,
                    localOpen.MyAs == peer.MyAs, clock, stop.Token);
            }
            catch (OperationCanceledException) when (lost.IsCancellationRequested && !lifetime.IsCancellationRequested)
            {
                await SendNotificationAsync(stream, peerName, sessionId, BgpNotificationMessage.ConnectionCollisionResolution, clock, lifetime.Token);
            }
            catch (OperationCanceledException) when (!lifetime.IsCancellationRequested)
            {
                BgpLog.HandshakeFailed(logger, peerName, "OPEN exchange timed out");
            }
            catch (BgpNotificationException ex)
            {
                BgpLog.Notification(logger, peerName, sessionId, "received", ex.Notification.ErrorCode, ex.Notification.ErrorSubcode);
            }
            catch (Exception ex) when (ex is IOException or SocketException or InvalidDataException)
            {
                if (progress.State == BgpSessionState.Established)
                {
                    BgpLog.SessionEnded(logger, peerName, sessionId, ex.Message);
                }
                else
                {
                    BgpLog.HandshakeFailed(logger, peerName, ex.Message);
                }
            }
            finally
            {
                lock (gate)
                {
                    if (ReferenceEquals(selected, candidate))
                    {
                        selected = null;
                    }

                    if (!outbound)
                    {
                        Volatile.Write(ref inboundOccupied, false);
                    }

                    progress.State = lifetime.IsCancellationRequested ? BgpSessionState.Idle : BgpSessionState.Active;
                }
            }
        }
    }

    /// <summary>
    /// Receives complete frames while an independent writer sends periodic KEEPALIVEs.
    /// </summary>
    /// <param name="stream">Established connection.</param>
    /// <param name="peerName">Peer identity for diagnostic events.</param>
    /// <param name="sessionId">Process-local ID shared by diagnostics and live commands.</param>
    /// <param name="peer">Validated peer OPEN.</param>
    /// <param name="outbound">Whether this connection was initiated locally.</param>
    /// <param name="holdSeconds">Negotiated hold time; zero disables both protocol timers.</param>
    /// <param name="capabilities">Negotiated families and directional next-hop capabilities.</param>
    /// <param name="clock">Protocol timer clock.</param>
    /// <param name="token">Ends both directions of this connection.</param>
    private async Task RunEstablishedAsync(Stream stream, string peerName, string sessionId, BgpOpenMessage peer, bool outbound,
        ushort holdSeconds, BgpMpCapabilities capabilities, BgpAddPath addPath, bool internalPeer, TimeProvider clock, CancellationToken token)
    {
        var hold = holdSeconds == 0 ? Timeout.InfiniteTimeSpan : TimeSpan.FromSeconds(holdSeconds);
        using var expired = new CancellationTokenSource();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token, expired.Token);
        using var writeGate = new SemaphoreSlim(1, 1);
        await using var timer = clock.CreateTimer(_ =>
        {
            expired.Cancel();
        }, null, hold, Timeout.InfiniteTimeSpan);
        Task reader = ReceiveAsync();
        Task writer = KeepaliveAsync();
        Task? advertisements = null;
        var ready = LiveCommands is null ? null : new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task? commands = LiveCommands is { } live && ready is not null ? RunCommandsAsync(live, ready.Task) : null;
        try
        {
            try
            {
                Established?.Invoke(peer, outbound);
                var updates = SessionUpdates?.Invoke(addPath.Send, stop.Token) ?? OutboundUpdates?.Invoke(stop.Token);
                if (updates is not null || EndOfRib is not null || commands is not null)
                {
                    advertisements = SendUpdatesAsync(updates ?? AsyncEnumerable.Empty<BgpUpdateMessage>());
                    await Task.WhenAny(reader, writer, advertisements, commands ?? advertisements);
                }
                else
                {
                    await Task.WhenAny(reader, writer);
                }
            }
            finally
            {
                await stop.CancelAsync();
                await Task.WhenAll(reader, writer, advertisements ?? Task.CompletedTask, commands ?? Task.CompletedTask);
            }
        }
        catch (OperationCanceledException) when (expired.IsCancellationRequested && !token.IsCancellationRequested)
        {
            BgpLog.HoldExpired(logger, peerName, sessionId, BgpSessionState.Established);
            await SendNotificationAsync(stream, peerName, sessionId, BgpNotificationMessage.HoldTimerExpired, clock, token);
        }

        async Task RunCommandsAsync(BgpLiveCommands source, Task replayComplete)
        {
            await replayComplete.WaitAsync(stop.Token);
            await source.ServeSessionAsync(PeerName, sessionId, capabilities, addPath.Send, internalPeer, WriteCommandAsync, stop.Token);

            ValueTask WriteCommandAsync(Memory<byte> frame, int length)
            {
                return WriteFrameAsync(BgpMessageType.Update, frame, length);
            }
        }

        async Task ReceiveAsync()
        {
            byte[] buffer = new byte[BgpMessageHeader.MaxLength];
            while (true)
            {
                var header = await BgpMessageReader.ReadAsync(stream, buffer, stop.Token)
                    ?? throw new EndOfStreamException("Peer closed the established connection.");
                var payload = buffer.AsMemory(BgpMessageHeader.Size, header.Length - BgpMessageHeader.Size);
                var type = (BgpMessageType)header.Type;
                if (type == BgpMessageType.Notification)
                {
                    throw new BgpNotificationException(BgpNotificationMessage.Read(payload.Span));
                }

                if (!(type == BgpMessageType.Keepalive && payload.IsEmpty) && type != BgpMessageType.Update)
                {
                    throw new InvalidDataException($"Unexpected BGP frame in Established: {header.Type}/{header.Length}.");
                }

                if (holdSeconds != 0)
                {
                    timer.Change(hold, Timeout.InfiniteTimeSpan);
                }

                if (type == BgpMessageType.Update)
                {
                    if (BgpEndOfRib.ReadFamily(payload) is { } family)
                    {
                        if (family == BgpAfi.Ipv6 && !capabilities.Ipv6)
                        {
                            throw new InvalidDataException("Received IPv6 EOR without negotiated IPv6 unicast.");
                        }
                        BgpLog.EndOfRib(logger, peerName, sessionId, "received", family);
                        EndOfRibReceived?.Invoke(family);
                    }
                    if (DecodedUpdateReceived is not null || Ipv4UpdateReceived is not null)
                    {
                        var decoded = BgpUpdateMessage.Read(payload, addPath.Receive);
                        if (!capabilities.Allows(decoded, sending: false))
                        {
                            throw new InvalidDataException("Received an unnegotiated MP family or next-hop encoding.");
                        }
                        DecodedUpdateReceived?.Invoke(decoded);
                        Ipv4UpdateReceived?.Invoke(decoded);
                    }
                    UpdateReceived?.Invoke(payload);
                }
            }
        }

        async Task KeepaliveAsync()
        {
            var interval = holdSeconds == 0 ? Timeout.InfiniteTimeSpan : hold / 3;
            byte[] buffer = new byte[BgpMessageHeader.Size];
            while (true)
            {
                await Task.Delay(interval, clock, stop.Token);
                await WriteFrameAsync(BgpMessageType.Keepalive, buffer, 0);
            }
        }

        async Task SendUpdatesAsync(IAsyncEnumerable<BgpUpdateMessage> updates)
        {
            byte[] buffer = new byte[BgpMessageHeader.MaxLength];
            bool logReplay = logger.IsEnabled(LogLevel.Information);
            long started = logReplay ? clock.GetTimestamp() : 0;
            long written = 0;
            bool reported = false;
            await foreach (var update in updates.WithCancellation(stop.Token))
            {
                stop.Token.ThrowIfCancellationRequested();
                if (!capabilities.Allows(update, sending: true))
                {
                    if (!reported)
                    {
                        BgpLog.UnsupportedFamily(logger, peerName, sessionId);
                        reported = true;
                    }
                    continue;
                }
                var outboundUpdate = BgpRoutePolicyAttributes.ForPeer(update, internalPeer);
                int length = outboundUpdate.Write(buffer.AsSpan(BgpMessageHeader.Size), addPath.Send);
                await WriteFrameAsync(BgpMessageType.Update, buffer, length);
                written++;
            }

            if (logReplay)
            {
                BgpLog.ReplayCompleted(logger, peerName, sessionId, written, clock.GetElapsedTime(started).TotalMilliseconds);
            }
            ready?.TrySetResult();
            if (EndOfRib is not null)
            {
                await EndOfRib.SendAsync(capabilities.Ipv6, WriteMarker, clock, stop.Token);
            }
            await Task.Delay(Timeout.InfiniteTimeSpan, stop.Token);

            async ValueTask WriteMarker(BgpUpdateMessage marker)
            {
                int length = marker.Write(buffer.AsSpan(BgpMessageHeader.Size), addPath.Send);
                await WriteFrameAsync(BgpMessageType.Update, buffer, length);
                BgpLog.EndOfRib(logger, peerName, sessionId, "sent", marker.Attributes.Count == 0 ? BgpAfi.Ipv4 : BgpAfi.Ipv6);
            }
        }

        async ValueTask WriteFrameAsync(BgpMessageType type, Memory<byte> buffer, int length)
        {
            await writeGate.WaitAsync(stop.Token);
            try
            {
                await BgpMessageWriter.WriteAsync(stream, (byte)type, buffer, length, stop.Token);
            }
            finally
            {
                writeGate.Release();
            }
        }
    }

    /// <summary>
    /// Attempts the terminal notification without letting a dead connection stall cleanup.
    /// </summary>
    /// <param name="stream">Closing connection.</param>
    /// <param name="peerName">Peer identity for diagnostic events.</param>
    /// <param name="sessionId">Established session ID or a dash during the handshake.</param>
    /// <param name="notification">The terminal reason to send to the peer.</param>
    /// <param name="clock">Write timeout clock.</param>
    /// <param name="token">Supervisor cancellation token.</param>
    private async Task SendNotificationAsync(Stream stream, string peerName, string sessionId, BgpNotificationMessage notification,
        TimeProvider clock, CancellationToken token)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(1), clock);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token, timeout.Token);
        byte[] buffer = new byte[BgpMessageHeader.Size + 2 + notification.Data.Length];
        int length = notification.Write(buffer.AsSpan(BgpMessageHeader.Size));
        try
        {
            await BgpMessageWriter.WriteAsync(stream, (byte)BgpMessageType.Notification, buffer, length, stop.Token);
            BgpLog.Notification(logger, peerName, sessionId, "sent", notification.ErrorCode, notification.ErrorSubcode);
        }
        catch (Exception ex) when (ex is IOException or SocketException || ex is OperationCanceledException && timeout.IsCancellationRequested)
        {
            BgpLog.NotificationFailed(logger, peerName, sessionId, ex.Message);
        }
    }

    /// <summary>
    /// Per-connection selection state, accessed under the manager's gate.
    /// </summary>
    /// <param name="Outbound">True when initiated locally.</param>
    /// <param name="Lost">Cancels only this candidate when a collision replaces it.</param>
    /// <param name="Progress">Phase of this candidate's direction; not reused until its task finishes.</param>
    private sealed record Candidate(bool Outbound, CancellationTokenSource Lost, ConnectionProgress Progress);

    /// <summary>
    /// One slot per direction: the accept loop admits one inbound candidate and the dial loop awaits one outbound candidate.
    /// </summary>
    private sealed class ConnectionProgress
    {
        /// <summary>
        /// Publishes progress to observers without taking the collision-selection lock.
        /// </summary>
        internal volatile BgpSessionState State = BgpSessionState.Idle;
    }
}
