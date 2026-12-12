# BgpConsole guide

[Architecture overview and animated session walkthrough](architecture/README.md)

[Benchmark results: up to 51.2 million announcements](benchmarks.md)

1. [Your first BGP session](01-first-session.md) — Connect two loopback peers and verify a withdrawal.
2. [Configure peers](02-peer-configuration.md) — Understand each setting in `peers.json`.
3. [Announce routes and verify receipt](03-routes-and-receipts.md) — Write a route CSV and read the receiver's dump.
4. [Send live commands](04-live-commands.md) — Announce or withdraw a route without restarting.
5. [Negotiate optional features](05-protocol-options.md) — Use IPv6, extended next hops, ADD-PATH and End-of-RIB.

The [runnable examples](examples/) are shared across the guide. Run the commands from the repository root.
