# BgpGen

BgpGen is a BGP route generator written in C# for [fast](#benchmarks-bgpgen-vs-exabgp), memory-efficient
scale testing with millions of IPv4 and IPv6 routes.
It runs on both Linux and Windows with .NET 10.

**[Run your first BGP session](docs/01-first-session.md)** — connect two peers on loopback, announce a route, and verify a withdrawal. No router or admin privileges needed.

## Download and run

Choose a package from [GitHub Releases](https://github.com/jjsridharan/BgpGen/releases).
Until the first release is published, use the source instructions below.
Verify the archive against `SHA256SUMS`, extract it into a new directory,
then run the corresponding command from that directory.

| Package suffix | Requirement | First command |
|---|---|---|
| `win-x64.zip` | Windows x64, runtime included | `.\BgpGen.exe --help examples` |
| `linux-x64.tar.gz` | Linux x64 (glibc), runtime included | `./BgpGen --help examples` |
| `portable.zip` | .NET 10 runtime | `dotnet BgpGen.dll --help examples` |

On Windows use `Get-FileHash -Algorithm SHA256 <archive>`; on Linux use
`sha256sum <archive>`. Compare the digest with the entry for that filename.
See the [changelog](https://github.com/jjsridharan/BgpGen/blob/main/CHANGELOG.md)
for release notes.

## Explore the CLI

From the repository root, run `dotnet run --project src/BgpGen -- --help`.
For an offline walkthrough, try `dotnet run --project src/BgpGen -- --help examples`.
Help and `--version` do not need a configuration file or open sockets.

Build and publish outputs include the loopback configurations and CSV files
under `docs/examples`. Open both terminals in the application directory shown
by `--help examples` and run the printed commands directly.

| Topic | What it covers |
|---|---|
| `--help config` | Required JSON keys, defaults, ports and path resolution |
| `--help routes` | CSV columns, route attributes and receive dumps |
| `--help commands` | JSON Lines, session IDs, announcements, withdrawals and replies |
| `--help capabilities` | IPv6, extended next hops, ADD-PATH and End-of-RIB |
| `--help examples` | Two-terminal loopback demo and receipt verification |

`-h` and `help <topic>` also work. Set `NO_COLOR=1` or redirect stdout for
plain text. Live `--commands` replies remain JSON Lines, not styled terminal text.

### Runtime diagnostics

By default, stderr shows each dataset load, bound listener, established session
and completed initial replay. Replay counts **UPDATE frames written locally**,
not individual prefixes or remote receipts. One frame can carry many prefixes.

| Switch | What appears on stderr |
|---|---|
| `--verbose` or `--log-level debug` | Also show connection attempts, retries, negotiated capabilities and End-of-RIB markers |
| `--log-level information` | Default lifecycle milestones, warnings and errors |
| `--log-level warning` | Connection failures, unexpected disconnects, NOTIFICATIONs, timeouts, skipped families and errors |
| `--log-level error` | Errors only |
| `--log-level none` | No operational logging; invalid arguments and fatal failures still explain the exit |

Use either `--verbose` or `--log-level`, not both. Redirected stderr uses plain
UTC timestamps, severity and numeric event IDs. For in-process use, pass an
`ILogger<BgpPeerSessionManager>` to the constructor; the parameterless constructor
uses `NullLogger`. No process-wide trace listener is installed.

## What does a BGP controller test look like?

A BGP controller learns routes from its peers and applies policy to decide
what to advertise back. One example is [Route Aggregation as a Service
(US12689586B2)](https://patents.google.com/patent/US12689586B2/en): the service
compares routes from multiple routers, finds common prefixes, and returns
smaller routing tables to those routers.

![Before: four routers peer with the controller. After: four BgpGen peers establish the same sessions, whether hosted by one process or several.](docs/architecture/controller-test.png)

To test an aggregation policy, have A and B each announce one of two adjacent
prefixes. C and D record what the controller advertises to them. If the policy calls
for a summary, check that the receiving peer sees it. Then withdraw one prefix
and check that the new advertisements match the policy. Repeat with more peers
and routes to measure how long the controller takes to converge.

## Why a BGP speaker instead of a router?

**Use BgpGen when the controller is the system under test.** To check whether
it advertises the right summary after a withdrawal, you need peers that send
known routes and record the controller's response. Hosting several peers in one
process saves the time spent provisioning and configuring individual router
images and can reduce lab compute costs. No forwarding topology is needed.
For larger tests, spread the peers across VMs or containers. BgpGen speaks BGP; it
doesn't maintain a routing information base (RIB), select paths, or forward packets.

**Use vendor images or physical routers for end-to-end testing.** If the
question is whether the controller interoperates with a particular network OS,
use that implementation: Arista vEOS or a Cisco or Juniper router image, for
example. If the question is whether traffic follows the intended path, test
the forwarding topology. BgpGen complements those tests; it doesn't replace them.

## Architecture

![Two independent peers share a route snapshot in one BgpGen process and exchange BGP updates with the same controller.](docs/architecture/peer-topology.png)

BgpGen parses each distinct route CSV once. Each peer replays its routes
using the capabilities negotiated on its own connection. If one peer reconnects,
it starts its replay again without restarting the others.

### Two prefixes out, one summary back

![BgpGen sends two adjacent /25 prefixes after TCP and BGP setup. The controller applies its aggregation policy and announces the /24 back; BgpGen records it in received.csv.](docs/architecture/route-lifecycle.gif)

In this test, the controller is configured to advertise the summary back to
the same peer. [Architecture details](docs/architecture/README.md).

## Test a route change

Session IDs start at `"1"` and increase across all peers in one BgpGen process.
The bracketed ID after the peer name in diagnostics matches the JSON `session`
string. Use a fresh `ready` event after reconnects or restarts; IDs reset on restart.

After BgpGen sends its initial CSV announcements, you can announce or
withdraw prefixes on the same established session. Start BgpGen with
`--commands` and wait for `ready`. To test what happens to the `/24` summary
when one `/25` disappears, replace `SESSION` with the session ID from that
event and send this line on stdin:

```json
{"id":"w1","session":"SESSION","op":"withdraw","prefix":"203.0.113.0/25"}
```

The session stays up. Check `received.csv` for the controller's response, then
reannounce the `/25` to test recovery. See [live announcements and withdrawals](docs/04-live-commands.md).

## Test BGP capabilities

What happens when one of two paths to the same prefix disappears? Negotiate
ADD-PATH, announce both paths, then withdraw just one by its path ID. You can
also test IPv6 unicast, IPv4 routes with IPv6 next hops, and how the controller
handles a delayed End-of-RIB marker. See [protocol options and examples](docs/05-protocol-options.md).

## Benchmarks: BgpGen vs. ExaBGP

To compare BgpGen builds on your own machine, run the
[single- and multi-peer loopback benchmarks](benchmarks/BgpGen.Benchmarks/README.md).

**103.6 million BGP announcements across 128 peers in under 16 seconds, in both runs.**
We converted a [RIPE RIS Internet routing-table snapshot (MRT)](https://data.ris.ripe.net/rrc23/2026.12/bview.20261212.0000.gz)
to CSV, filtering out routes with unsupported attributes or AS paths and replacing
next hops with lab addresses. Each peer replayed the same **809,136 distinct
prefixes**: 658,156 IPv4 and 150,980 IPv6.

| Sender | Peers | Generator VMs | Announcements per run | Cold-start delivery times |
|---|---:|---:|---:|---|
| BgpGen | 1 | 1 | 809,136 | 4.838 s, 3.165 s, 3.161 s |
| ExaBGP 5.0.15 | 1 | 1 | 809,136 | 274.634 s, 273.531 s |
| BgpGen | 16 | 1 | 12,946,176 | 3.440 s, 3.695 s, 3.579 s |
| **BgpGen** | **128** | **4** | **103,569,408** | **15.884 s, 15.757 s** |

We ran one sender process per Linux VM and one passive BgpGen receiver on a
separate Windows VM. Each time runs from the first sender launch to the last
expected announcement at the receiver NIC, including parsing and TCP setup.
ExaBGP was tested only at one peer for this workload; about 261 seconds elapsed
before its first TCP SYN in each run.

These timings compare cold starts with BgpGen's CSV input and ExaBGP's static
routes. They do not compare steady-state throughput or protocol capabilities.

[Full benchmark report: snapshot filtering, VM specifications, and results](docs/benchmarks.md).

---

[User guide](docs/README.md) · [Examples](docs/examples/) · [Tests](tests/BgpGen.Tests/) · [Product roadmap](ROADMAP.md)
