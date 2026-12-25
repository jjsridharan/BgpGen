# 04. Send live commands

There are only two BGP peers: **BgpGen** and **the peer under test**.
In the [loopback walkthrough](01-first-session.md), the remote peer is a second
BgpGen process. In a controller test, it is the BGP controller itself.

Start the local BgpGen with `--commands` in addition to `--config`. Type
JSON commands in its terminal or pipe them in from a script (stdin). BgpGen
prints replies on stdout and logs on stderr. No third peer or command server
is needed. A header-only CSV is valid if all routes will be dynamic.

1. Read one JSON object per stdout line. Wait for `{"event":"ready","peer":"router-a","session":"1"}` for the intended peer.
   This means the initial CSV writes completed **locally**, not that the peer
   installed the routes. Delayed or withheld EOR does not block this event.
   IDs are decimal strings assigned at establishment, starting at `"1"` across
   all peers in one process. A reconnect gets a new ID. Peers can finish their
   initial writes in a different order, so match `ready` by peer, not by number.
   Discard saved IDs on process restart: numbers can be reused.
2. Use that quoted session string in each stdin command. With the loopback
   peers from chapter 1, replace `SESSION` and enter one line at a time:

   ```jsonl
   {"id":"a1","session":"SESSION","op":"announce","prefix":"198.51.100.0/24","nextHop":"192.0.2.1","asPath":[64512],"origin":"igp"}
   {"id":"w1","session":"SESSION","op":"withdraw","prefix":"198.51.100.0/24"}
   ```

3. Read the result: `{"id":"a1","session":"SESSION","status":"written"}`.
   `written` means BgpGen completed its local write; it is not an acknowledgment
   from the remote peer. In the loopback example, check the remote BgpGen's
   `output` file for the route. The command ID is for correlation, **not**
   deduplication. Repeating an announcement, even unchanged, sends it again.

```mermaid
sequenceDiagram
    participant B as BgpGen
    participant P as Remote BGP peer
    Note over B: Prints ready with the session ID
    Note over B: You type the announce command here
    B-)P: BGP UPDATE announcing 198.51.100.0/24
    Note over B: Prints written for command a1
    Note over P: Check receipt here
```

IPv6 uses the same syntax with IPv6 prefixes and next hops. IPv4 with an IPv6
next hop requires negotiated extended-next-hop permission. Supply all three
announcement attributes (`nextHop`, `asPath`, `origin`); omit them for
withdrawals. Supply `pathId` only when ADD-PATH send is negotiated for the
prefix family; in that case it is mandatory, including for withdrawals.

Commands are processed in order. Errors such as `invalid_prefix`,
`invalid_command`, `path_id_required`, `path_id_not_negotiated`,
`family_not_negotiated`, and `update_too_large` do not reset a healthy session.
Input is limited to 65,536 characters per line; a line without a usable ID
returns a null correlation ID. Before readiness commands return `not_ready`.
After reconnect, wait for a new `ready`; a previous session ID returns
`stale_session` once a replacement is ready. `delivery_unknown` means a write
could not be confirmed; commands are never rerouted or retried on another
session. Only the CSV replays. Closing stdin ends command input, not BGP.

[Previous: Announce routes and verify receipt](03-routes-and-receipts.md) | [Guide index](README.md) | [Next: Negotiate optional features](05-protocol-options.md)
