# BgpGen loopback comparison

2026-12-25 10:13 UTC | Ubuntu 26.04.1 LTS X64 | 16 logical CPUs available | .NET 10.0.16 | Release

- Baseline: `327890466b7c81b404cc54232f32f1e3ec18af13`
- Candidate: `327890466b7c81b404cc54232f32f1e3ec18af13 + local changes`
- Measured launches per side per workload: 6. One extra warm-up per side discarded. Order alternates by round.
- IPv4 and IPv6 routes per nonempty peer: 10,000 each.
- All 72 measured launches passed receiver-side verification. Positive elapsed-time deltas mean slower.

## Launch to last receiver's End-of-RIB

| Workload | Peers | Total announcements | Baseline ms, median [min-max] | Candidate ms, median [min-max] | Delta | Candidate routes/s |
|---|---:|---:|---:|---:|---:|---:|
| empty | 1 | 0 | 229.35 [219.53-246.46] | 324.42 [318.85-340.39] | +41.5% | - |
| shared | 1 | 20,000 | 329.87 [320.43-357.20] | 433.06 [416.58-469.22] | +31.3% | 46,183 |
| shared | 8 | 160,000 | 361.59 [353.39-369.27] | 464.66 [452.41-487.37] | +28.5% | 344,341 |
| distinct | 8 | 160,000 | 791.99 [750.27-831.06] | 869.66 [847.05-923.24] | +9.8% | 183,979 |
| shared | 32 | 640,000 | 441.90 [434.56-463.39] | 550.09 [539.22-563.84] | +24.5% | 1,163,453 |
| shared | 96 | 1,920,000 | 555.74 [545.88-579.69] | 666.91 [656.17-674.55] | +20.0% | 2,878,963 |

## Session setup, resource use and live changes (medians)

| Workload | Peers | Build | All handshakes ms | UPDATE frames | CPU ms | Peak MiB | Withdraw ms | Restore ms |
|---|---:|---|---:|---:|---:|---:|---:|---:|
| empty | 1 | baseline | 184.86 | 0 | 240.0 | 36.8 | - | - |
| empty | 1 | candidate | 281.46 | 0 | 340.0 | 40.0 | - | - |
| shared | 1 | baseline | 247.63 | 56 | 340.0 | 49.5 | 15.13 | 3.42 |
| shared | 1 | candidate | 353.39 | 56 | 445.0 | 52.4 | 15.23 | 3.13 |
| shared | 8 | baseline | 255.32 | 448 | 640.0 | 57.5 | 19.33 | 6.07 |
| shared | 8 | candidate | 354.73 | 448 | 745.0 | 60.5 | 18.54 | 5.93 |
| distinct | 8 | baseline | 676.36 | 448 | 1220.0 | 101.8 | 19.71 | 6.26 |
| distinct | 8 | candidate | 758.30 | 448 | 1270.0 | 104.0 | 18.76 | 5.93 |
| shared | 32 | baseline | 360.45 | 1,792 | 1395.0 | 72.6 | 28.53 | 44.16 |
| shared | 32 | candidate | 464.08 | 1,792 | 1540.0 | 77.5 | 28.59 | 44.00 |
| shared | 96 | baseline | 373.74 | 5,376 | 2775.0 | 79.0 | 53.06 | 48.38 |
| shared | 96 | candidate | 470.54 | 5,376 | 2925.0 | 80.1 | 54.31 | 47.88 |

## How to interpret these numbers

- One new sender process per trial, default logging redirected, `--commands` enabled. CSV generation, listener setup and builds are excluded. Shared peers reuse one file; distinct peers have disjoint files. Empty measures startup with no routes.
- Start immediately before launching `dotnet`. Handshake ends after the last OPEN/KEEPALIVE exchange. Delivery includes startup, CSV parsing, handshake, initial advertisements and decoding through both EOR markers on every original TCP connection. Handshake and delivery overlap across peers.
- Each receiver checks the sender identity, IPv6 negotiation, exact ordered IPv4 /32 and IPv6 /128 inventories and both markers. Frame counts exclude markers. Throughput divides total announcements by median delivery time, not just the transmission interval.
- CPU time and peak working set are for the sender only, sampled after all ready events and EORs, before live commands. CPU is cumulative across cores. Withdrawal and restoration are separate sequential waves, one IPv4 change per peer, including JSON command/reply and receiver verification. No changes are sent for empty tables.
- Both processes share a host. These are not NIC timestamps, controller convergence, sustained throughput, or proof of a regression. Inspect ranges and repeat on an idle, comparable machine. No performance threshold gates merging.

Sender DLL SHA-256 (baseline): `FF6EA843BBB9E54B992CD8784D403588228549C42B2F8D755BF20ECB8AA73466`

Sender DLL SHA-256 (candidate): `239F0DA0592B04F73AC137406DED48C5B28FB95848CF9A647EB1EF2BACE72409`
