# Benchmark: time to deliver BGP announcements

For a repeatable **local before/after** comparison, use the
[loopback benchmark project](../benchmarks/BgpGen.Benchmarks/README.md).
Its receiver validates decoded routes and EOR; the historical network
measurements below use different timing boundaries.

## Setup

These benchmarks compare specific workloads and configurations. ExaBGP was configured using static routes, while BgpGen used CSV-based route inputs. Results represent cold-start delivery performance and should not be interpreted as a general comparison of protocol implementations, steady-state throughput or supported capabilities.

On December 12, 2026, we ran 11 cold launches against one of our internal BGP
controllers, using the same build throughout. Each emulated peer established its own BGP session over IPv6
TCP and announced an equal number of IPv4 `/32` and IPv6 `/128` routes.
Inputs were staged before launch: a route CSV per BgpGen peer, or equivalent
static routes for ExaBGP 5.0.15. Each generator process loaded its own inputs.

The clock started at generator process launch, before parsing or connecting.
For multi-VM runs we coordinated the starts and used the earliest actual launch,
aligning each generator to the controller capture using its first TCP SYN.
The clock stopped at the last complete UPDATE needed to reach the planned count
for every peer and address family at the controller NIC. Capture timestamps,
not the time to analyze the capture, determined the finish.

This measures cold-start delivery. It does not check individual route attributes
or wait for the controller to process, install, aggregate or advertise routes back.

## VMs

| Role | Azure SKU | OS | vCPUs per VM | Memory per VM |
|---|---|---|---:|---:|
| Generator | `Standard_E16s_v6` | Linux | 16 | 128 GiB |
| Receiver (internal controller or passive BgpGen) | `Standard_D96s_v6` | Windows | 96 | 384 GiB |

The receiver always had a dedicated VM. Generator VM counts below exclude
that VM. In the internal-controller runs, each generator VM hosted one process
with multiple peer sessions.

## Results

**Matched comparison.** Both tools ran separately on the same single generator
VM with 10,000 IPv4 and 10,000 IPv6 announcements per peer. Each cell is one
elapsed time, not an average.

| Peers | Total announcements | BgpGen | ExaBGP 5.0.15 |
|---:|---:|---:|---:|
| 16 | 320,000 | 1.255 s | 95.742 s |
| 32 | 640,000 | 1.982 s | 191.360 s |
| 64 | 1,280,000 | 5.410 s | 394.087 s |
| 96 | 1,920,000 | 7.185 s | 579.420 s |

**Distributed BgpGen runs against the internal controller.** These increased both routes per peer and
generator capacity; they are not single-VM speedup measurements.

| Peers | IPv4 + IPv6 routes per peer | Peers per generator VM | Total announcements | Elapsed |
|---:|---|---|---:|---:|
| 96 | 50,000 + 50,000 | 48 + 48 | 9,600,000 | 21.447 s |
| 128 | 50,000 + 50,000 | 43 + 43 + 42 | 12,800,000 | 26.718 s |
| 256 | 100,000 + 100,000 | 43 + 43 + 43 + 43 + 42 + 42 | 51,200,000 | 89.905 s |

### Passive receiver: 51.2 million announcements

We repeated the largest workload with **one passive BgpGen process** in place
of the internal controller. It accepted BGP sessions but did not select or
reflect routes. Both runs used six generator VMs and 256 peers, each announcing
100,000 IPv4 and 100,000 IPv6 routes. We tested two sender process layouts:

| BgpGen sender processes | Placement | Peers per process | Launch to last announcement at receiver NIC |
|---:|---|---:|---:|
| 6 | 1 process per generator VM | 42 or 43 | **21.340 s** |
| 256 | 42 or 43 processes per generator VM | 1 | **6.662 s** |

For comparison, the six-process run against the internal controller took
**89.905 s** for the same announcement count. These are individual delivery
measurements, not controller processing or convergence times.

After delivery, all 256 original sessions remained established for **15 minutes
and 3 seconds** in each passive-receiver run. The soak is not part of the
delivery times above.

## Why the host-route comparison stops at 96 peers

We limited the head-to-head comparison to the four single-VM workloads to bound
test time. The largest of those took ExaBGP 579.420 seconds, including startup.
The larger stages measured BgpGen scale only. We did not test or estimate
ExaBGP's time or capacity for those workloads.

## Internet-derived routes: cold-start delivery to a passive BgpGen receiver

For this separate experiment, we used the [RIPE RIS RRC23 snapshot from December 12, 2026 at 00:00 UTC](https://data.ris.ripe.net/rrc23/2026.12/bview.20261212.0000.gz). We selected the IPv4 and IPv6 peer views from AS 18106 and retained **658,156 IPv4 and 150,980 IPv6 prefixes**. We excluded routes with unsupported attributes or AS paths (including four-octet ASNs), replaced next hops with lab addresses, and used an iBGP local preference of 100 where none was present. This is a filtered replay, not the full Internet table.

### One peer: BgpGen vs. ExaBGP

Each tool ran as one sender process on the same Linux generator VM, announcing the same **809,136 prefixes** to one passive BgpGen receiver on a separate Windows VM. We staged equivalent CSV and ExaBGP static-route inputs before launch. The clock included parsing and TCP setup and stopped when the last expected announcement arrived at the receiver NIC.

| Sender | Cold-start delivery times, in run order | Summary |
|---|---|---|
| BgpGen | 4.8380 s, 3.1652 s, 3.1606 s | Median **3.1652 s** (3 runs) |
| ExaBGP 5.0.15 | 274.6335 s, 273.5305 s | Mean **274.0820 s** (2 runs) |

ExaBGP took **261.59 s** and **260.44 s** to issue its first TCP SYN. From that SYN to the last announcement, the two runs took **13.04 s** and **13.09 s**. Most of the elapsed time preceded the connection attempt; these cold-start numbers are not a comparison of wire throughput. We stopped ExaBGP after the two single-peer trials for this workload.

### BgpGen: replaying the same view across peers

| Peers | Placement | Announcements per run | Cold-start delivery times, in run order |
|---:|---|---:|---|
| 16 | 1 generator VM, 1 process | 12,946,176 | 3.4402 s, 3.6953 s, 3.5788 s (median **3.5788 s**) |
| 128 | 4 generator VMs, 1 process and 32 peers per VM | 103,569,408 | **15.8836 s**, **15.7572 s** |

The receiver remained one passive BgpGen process. Each sender process loaded the shared route file once and replayed it on each session. The 128-peer result therefore counts **103.6 million announcements, not 103.6 million distinct destinations**. The counters checked the planned IPv4 and IPv6 totals for each peer; these timings do not measure controller convergence or policy correctness.
