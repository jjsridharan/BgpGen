using System.Net;
using Microsoft.Extensions.Logging;

namespace BgpGen.Logging;

/// <summary>
/// Structured diagnostics for application and session milestones, not individual routes.
/// </summary>
internal static partial class BgpLog
{
    /// <summary>
    /// Reports one loaded dataset, even when multiple peers share it.
    /// </summary>
    /// <param name="logger">Application logger.</param>
    /// <param name="count">Number of CSV routes.</param>
    /// <param name="path">Input filename, relative to the configuration directory.</param>
    [LoggerMessage(100, LogLevel.Information, "Loaded {Count:N0} routes from {Path}")]
    internal static partial void RoutesLoaded(ILogger logger, int count, string path);

    /// <summary>
    /// Reports the actual endpoint, including an OS-assigned port.
    /// </summary>
    /// <param name="logger">Application logger.</param>
    /// <param name="endpoint">Bound listener.</param>
    [LoggerMessage(101, LogLevel.Information, "Listening on {Endpoint}")]
    internal static partial void ListenerStarted(ILogger logger, IPEndPoint endpoint);

    /// <summary>
    /// Reports an error that stops the application.
    /// </summary>
    /// <param name="logger">Application logger.</param>
    /// <param name="reason">Failure details.</param>
    [LoggerMessage(102, LogLevel.Error, "BgpGen: {Reason}")]
    internal static partial void Fatal(ILogger logger, string reason);

    /// <summary>
    /// Reports the negotiated session.
    /// </summary>
    /// <param name="logger">Session logger.</param>
    /// <param name="peer">Peer name or address.</param>
    /// <param name="sessionId">Process-local session ID.</param>
    /// <param name="address">Remote IP address.</param>
    /// <param name="asn">Remote AS number.</param>
    /// <param name="direction">TCP connection direction.</param>
    /// <param name="holdSeconds">Negotiated hold time, zero when disabled.</param>
    [LoggerMessage(200, LogLevel.Information, "{Peer} [{SessionId}] established: {Address} AS {Asn}, {Direction}, hold {HoldSeconds}s")]
    internal static partial void SessionEstablished(ILogger logger, string peer, string sessionId, IPAddress address, ushort asn, string direction, ushort holdSeconds);

    /// <summary>
    /// Reports an unexpected session failure.
    /// </summary>
    /// <param name="logger">Session logger.</param>
    /// <param name="peer">Peer name or address.</param>
    /// <param name="sessionId">Process-local session ID.</param>
    /// <param name="reason">Failure details.</param>
    [LoggerMessage(201, LogLevel.Warning, "{Peer} [{SessionId}] disconnected: {Reason}")]
    internal static partial void SessionEnded(ILogger logger, string peer, string sessionId, string reason);

    /// <summary>
    /// Reports an unsuccessful TCP connection attempt.
    /// </summary>
    /// <param name="logger">Session logger.</param>
    /// <param name="peer">Peer name or address.</param>
    /// <param name="endpoint">Remote socket endpoint.</param>
    /// <param name="reason">Failure details.</param>
    [LoggerMessage(202, LogLevel.Warning, "{Peer} connection to {Endpoint} failed: {Reason}")]
    internal static partial void ConnectionFailed(ILogger logger, string peer, IPEndPoint endpoint, string reason);

    /// <summary>
    /// Reports failure before the connection was established.
    /// </summary>
    /// <param name="logger">Session logger.</param>
    /// <param name="peer">Peer name or address.</param>
    /// <param name="reason">Failure details.</param>
    [LoggerMessage(203, LogLevel.Warning, "{Peer} handshake failed: {Reason}")]
    internal static partial void HandshakeFailed(ILogger logger, string peer, string reason);

    /// <summary>
    /// Reports an outbound dial attempt.
    /// </summary>
    /// <param name="logger">Session logger.</param>
    /// <param name="peer">Peer name or address.</param>
    /// <param name="endpoint">Remote socket endpoint.</param>
    [LoggerMessage(204, LogLevel.Debug, "{Peer} connecting to {Endpoint}")]
    internal static partial void Connecting(ILogger logger, string peer, IPEndPoint endpoint);

    /// <summary>
    /// Reports the wait before another outbound attempt is considered.
    /// </summary>
    /// <param name="logger">Session logger.</param>
    /// <param name="peer">Peer name or address.</param>
    /// <param name="delay">Dial loop delay.</param>
    [LoggerMessage(205, LogLevel.Debug, "{Peer} next connection check in {Delay}")]
    internal static partial void Retry(ILogger logger, string peer, TimeSpan delay);

    /// <summary>
    /// Reports capabilities once per established session.
    /// </summary>
    /// <param name="logger">Session logger.</param>
    /// <param name="peer">Peer name or address.</param>
    /// <param name="sessionId">Process-local session ID.</param>
    /// <param name="ipv4">MP IPv4 negotiated.</param>
    /// <param name="ipv6">MP IPv6 negotiated.</param>
    /// <param name="sendExtended">Remote accepts extended next hops.</param>
    /// <param name="receiveExtended">Local accepts extended next hops.</param>
    /// <param name="send">Families with outbound path IDs.</param>
    /// <param name="receive">Families with inbound path IDs.</param>
    [LoggerMessage(206, LogLevel.Debug, "{Peer} [{SessionId}] negotiated MP IPv4={Ipv4}, IPv6={Ipv6}; extended next hop send={SendExtended}, receive={ReceiveExtended}; ADD-PATH send={Send}, receive={Receive}")]
    internal static partial void Capabilities(ILogger logger, string peer, string sessionId, bool ipv4, bool ipv6,
        bool sendExtended, bool receiveExtended, BgpAddPathFamilies send, BgpAddPathFamilies receive);

    /// <summary>
    /// Reports a received or successfully written NOTIFICATION.
    /// </summary>
    /// <param name="logger">Session logger.</param>
    /// <param name="peer">Peer name or address.</param>
    /// <param name="sessionId">Session ID or a dash before establishment.</param>
    /// <param name="direction">Sent or received.</param>
    /// <param name="errorCode">BGP error category.</param>
    /// <param name="errorSubcode">BGP error subcode.</param>
    [LoggerMessage(300, LogLevel.Warning, "{Peer} [{SessionId}] {Direction} NOTIFICATION {ErrorCode}/{ErrorSubcode}")]
    internal static partial void Notification(ILogger logger, string peer, string sessionId, string direction, byte errorCode, byte errorSubcode);

    /// <summary>
    /// Reports a failed terminal write without claiming delivery.
    /// </summary>
    /// <param name="logger">Session logger.</param>
    /// <param name="peer">Peer name or address.</param>
    /// <param name="reason">Failure details.</param>
    /// <param name="sessionId">Session ID or a dash before establishment.</param>
    [LoggerMessage(301, LogLevel.Warning, "{Peer} [{SessionId}] could not write NOTIFICATION: {Reason}")]
    internal static partial void NotificationFailed(ILogger logger, string peer, string sessionId, string reason);

    /// <summary>
    /// Reports the expired receiver deadline.
    /// </summary>
    /// <param name="logger">Session logger.</param>
    /// <param name="peer">Peer name or address.</param>
    /// <param name="sessionId">Session ID or a dash before establishment.</param>
    /// <param name="state">Phase in which the hold timer expired.</param>
    [LoggerMessage(302, LogLevel.Warning, "{Peer} [{SessionId}] hold timer expired in {State}")]
    internal static partial void HoldExpired(ILogger logger, string peer, string sessionId, BgpSessionState state);

    /// <summary>
    /// Reports completed local UPDATE writes, not remote receipt.
    /// </summary>
    /// <param name="logger">Session logger.</param>
    /// <param name="peer">Peer name or address.</param>
    /// <param name="sessionId">Process-local session ID.</param>
    /// <param name="updates">Written UPDATE frames before EOR.</param>
    /// <param name="elapsedMs">Elapsed replay time in milliseconds.</param>
    [LoggerMessage(400, LogLevel.Information, "{Peer} [{SessionId}] initial advertisements: UPDATE frames written={Updates:N0} in {ElapsedMs:F1} ms")]
    internal static partial void ReplayCompleted(ILogger logger, string peer, string sessionId, long updates, double elapsedMs);

    /// <summary>
    /// Reports an End-of-RIB marker.
    /// </summary>
    /// <param name="logger">Session logger.</param>
    /// <param name="peer">Peer name or address.</param>
    /// <param name="direction">Sent or received.</param>
    /// <param name="sessionId">Process-local session ID.</param>
    /// <param name="family">Marker address family.</param>
    [LoggerMessage(401, LogLevel.Debug, "{Peer} [{SessionId}] {Direction} {Family} unicast End-of-RIB")]
    internal static partial void EndOfRib(ILogger logger, string peer, string sessionId, string direction, BgpAfi family);

    /// <summary>
    /// Warns once per replay if negotiation excludes a batch.
    /// </summary>
    /// <param name="logger">Session logger.</param>
    /// <param name="peer">Peer name or address.</param>
    /// <param name="sessionId">Process-local session ID.</param>
    [LoggerMessage(402, LogLevel.Warning, "{Peer} [{SessionId}] skipping UPDATEs with an unnegotiated MP family or next-hop encoding")]
    internal static partial void UnsupportedFamily(ILogger logger, string peer, string sessionId);
}
