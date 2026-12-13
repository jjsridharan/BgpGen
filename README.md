# BgpGen

BgpGen is a BGP route generator written in C# for [fast](#benchmarks-bgpgen-vs-exabgp), memory-efficient
scale testing with millions of IPv4 and IPv6 routes.
It runs on both Linux and Windows with .NET 10.

**[Run your first BGP session](docs/01-first-session.md)** — connect two peers on loopback, announce a route, and verify a withdrawal. No router or admin privileges needed.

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

**Setup.** Each peer announced equal numbers of IPv4 and IPv6 routes to one
BGP controller. We ran the generators separately, one process per generator VM.
Elapsed time starts at the first generator launch and ends when the controller
NIC sees the planned announcement count from every peer. It includes startup
and route parsing, not controller convergence.

| Azure VM role | SKU | vCPUs per VM | Memory per VM | VMs per run |
|---|---|---:|---:|---:|
| Generator (Linux) | `Standard_E16s_v6` | 16 | 128 GiB | 1–6 |
| BGP controller (Windows) | `Standard_D96s_v6` | 96 | 384 GiB | 1 |

### Single VM · head-to-head

20,000 routes per peer. Same generator VM for both tools; one run per cell.

| Peers | Announcements | BgpGen | ExaBGP 5.0.15 |
|---:|---:|---:|---:|
| 16 | 320K | 1.255 s | 95.742 s |
| 32 | 640K | 1.982 s | 191.360 s |
| 64 | 1.28M | 5.410 s | 394.087 s |
| 96 | 1.92M | 7.185 s | 579.420 s |

### Multiple VMs · BgpGen scale-out

| Generator VMs | Peers | Routes per peer | Announcements | Elapsed |
|---:|---:|---:|---:|---:|
| 2 | 96 | 100K | 9.6M | 21.447 s |
| 3 | 128 | 100K | 12.8M | 26.718 s |
| 6 | 256 | 200K | **51.2M** | **89.905 s** |

**Why stop the ExaBGP comparison at 96 peers?** To keep the benchmark within
its time budget. Its 1.92-million-announcement run took 9 minutes 39 seconds.
The larger workloads were not tested with ExaBGP; this is not a capacity limit.
[Measurement details and peer placement](docs/benchmarks.md).

---

[User guide](docs/README.md) · [Examples](docs/examples/) · [Tests](tests/BgpGen.Tests/) · [Product roadmap](ROADMAP.md)
