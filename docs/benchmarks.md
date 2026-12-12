# Benchmark: time to deliver BGP announcements

## Setup

On December 12, 2026, we ran 11 cold launches sequentially against the same BGP
controller build. Each emulated peer established its own BGP session over IPv6
TCP and announced an equal number of IPv4 `/32` and IPv6 `/128` routes.
Inputs were staged before launch: a route CSV per BgpConsole peer, or equivalent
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
| BGP controller | `Standard_D96s_v6` | Windows | 96 | 384 GiB |

The controller always had a dedicated VM. Generator VM counts below exclude
that VM. Each generator VM hosted one process with multiple peer sessions.

## Results

**Matched comparison.** Both tools ran separately on the same single generator
VM with 10,000 IPv4 and 10,000 IPv6 announcements per peer. Each cell is one
elapsed time, not an average.

| Peers | Total announcements | BgpConsole | ExaBGP 5.0.15 |
|---:|---:|---:|---:|
| 16 | 320,000 | 1.255 s | 95.742 s |
| 32 | 640,000 | 1.982 s | 191.360 s |
| 64 | 1,280,000 | 5.410 s | 394.087 s |
| 96 | 1,920,000 | 7.185 s | 579.420 s |

**Distributed BgpConsole runs.** These increased both routes per peer and
generator capacity; they are not single-VM speedup measurements.

| Peers | IPv4 + IPv6 routes per peer | Peers per generator VM | Total announcements | Elapsed |
|---:|---|---|---:|---:|
| 96 | 50,000 + 50,000 | 48 + 48 | 9,600,000 | 21.447 s |
| 128 | 50,000 + 50,000 | 43 + 43 + 42 | 12,800,000 | 26.718 s |
| 256 | 100,000 + 100,000 | 43 + 43 + 43 + 43 + 42 + 42 | 51,200,000 | 89.905 s |

## Why ExaBGP stops at 96 peers

We limited the head-to-head comparison to the four single-VM workloads to bound
test time. The largest of those took ExaBGP 579.420 seconds, including startup.
The larger stages measured BgpConsole scale only. We did not test or estimate
ExaBGP's time or capacity for those workloads.
