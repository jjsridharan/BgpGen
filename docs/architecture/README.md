# Architecture

![Startup, per-peer connection selection, outbound replay and commands, and inbound observation.](overview.svg)

Read from top to bottom. Startup runs once; the connection and exchange stages
repeat for each peer. Dashed arrows mark optional paths. The bottom section
follows traffic in the opposite direction on the **same TCP connection**;
receiving runs concurrently with sending, not after replay.

**At startup.** The [host](../../src/BgpGen/Program.cs) validates the peer
definitions and loads one read-only snapshot per distinct route file. Peers that
reference different files use different snapshots.

**At connection time.** Peers bound to the same local endpoint share a TCP listener.
The host dispatches incoming connections by remote IP. Each [session manager](../../src/BgpGen/BgpPeerSessionManager.cs)
accepts connections and, unless configured as passive, also dials its peer.
The manager negotiates capabilities and runs its own replay and timers.

## Two prefixes out, one summary back

![BgpGen opens TCP, exchanges OPEN and KEEPALIVE messages with the controller, sends two adjacent /25 prefixes, and records the returned /24 in received.csv.](route-lifecycle.gif)

BgpGen reads `203.0.113.0/25` and `203.0.113.128/25` from `announcements.csv`.
The **controller**, not BgpGen, is configured to aggregate them and advertise
`203.0.113.0/24` back to this peer. The final row shows the action and prefix
columns in BgpGen's receive dump. It confirms receipt, not forwarding-table installation.

## Regenerate the visuals

**README figures:** Open the [controller test comparison](controller-test.html)
or [process topology](peer-topology.html) in a browser. Each PNG is a screenshot of the `svg` element at a
1280-pixel viewport width and 2x device scale. No external fonts or images are needed.

**Static architecture diagram:** Install Graphviz (`dot` on `PATH`) and Python
`diagrams==0.25.1`, then run `python docs/architecture/overview.py` from the
repository root. The [diagram source](overview.py) renders a standalone SVG.

**Session animation:** The [Manim scene](scenes.py) uses Manim Community 0.20.1
and Arial. From the repository root, render to a scratch directory:

```shell
python -m manim -qm --fps 15 --media_dir media docs/architecture/scenes.py RouteLifecycle
python docs/architecture/export_gif.py media/videos/scenes/720p15/RouteLifecycle.mp4 docs/architecture/route-lifecycle.gif
```

The GIF export uses a shared palette to keep the guide lightweight. Readers do
not need Manim.

For the article animations, render `FirstConnection`, `TwoPeers`, and
`NamespaceLayouts` using `-qk --fps 15` (3840 × 2160). Export their MP4s from
`2160p15` to [first-connection.gif](../articles/first-connection.gif),
[two-peers.gif](../articles/two-peers.gif), and
[namespace-layouts.gif](../articles/namespace-layouts.gif), respectively.
