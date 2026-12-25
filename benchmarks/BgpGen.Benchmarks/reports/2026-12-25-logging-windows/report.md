# BgpGen loopback comparison

2026-12-25 11:09 UTC | Microsoft Windows 10.0.26300 X64 | 16 logical CPUs available | .NET 10.0.16 | Release

- Baseline: `327890466b7c81b404cc54232f32f1e3ec18af13`
- Candidate: `327890466b7c81b404cc54232f32f1e3ec18af13 + local changes`
- Measured launches per variant per workload: 8. One extra warm-up per variant discarded. Order rotates by round.
- IPv4 and IPv6 routes per nonempty peer: 10,000 each.
- All 192 measured launches passed receiver-side verification. Positive elapsed-time deltas mean slower.

## Logging comparison: launch to final EOR (ms)

Baseline uses its original defaults. The same candidate DLL is launched with `--log-level none` (NullLogger), no flag (Information, labeled candidate), or `--verbose` (Debug). Ranges are observed min-max. Deltas subtract medians. This does not time interactive terminal rendering.

| Workload | Peers | Baseline | None | Info | Verbose | None - base | Info - none | Verbose - info |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| empty | 1 | 249.41 [241.19-258.21] | 339.00 [333.83-349.21] | 354.87 [351.66-365.99] | 360.08 [356.25-367.48] | 89.59 | 15.87 | 5.21 |
| shared | 1 | 318.98 [314.65-334.64] | 413.36 [404.91-429.09] | 429.04 [419.41-446.55] | 433.12 [429.48-466.60] | 94.37 | 15.68 | 4.08 |
| shared | 8 | 347.21 [342.36-354.56] | 441.56 [429.34-458.44] | 458.91 [449.20-475.38] | 471.18 [453.33-534.71] | 94.35 | 17.35 | 12.27 |
| distinct | 8 | 691.33 [663.04-716.15] | 804.87 [750.14-830.97] | 835.52 [753.36-860.85] | 797.46 [774.54-832.75] | 113.54 | 30.65 | -38.06 |
| shared | 32 | 431.98 [417.14-879.47] | 519.41 [496.19-833.02] | 548.12 [527.61-833.43] | 557.19 [527.42-830.91] | 87.43 | 28.71 | 9.07 |
| shared | 96 | 568.00 [547.67-873.22] | 659.76 [639.04-939.26] | 682.99 [659.27-989.77] | 710.81 [675.99-876.44] | 91.76 | 23.23 | 27.83 |

## Standalone CLI: launch to exit (ms)

Both streams are redirected. No BGP sessions. Only the candidate is tested for `--version`.

| Build | Option | Median [min-max] |
|---|---|---:|
| candidate | `--help` | 264.68 [258.98-272.24] |
| candidate | `--version` | 211.22 [202.63-218.79] |
| baseline | `--help` | 95.26 [88.41-110.04] |

## Launch to last receiver's End-of-RIB

| Workload | Peers | Total announcements | Baseline ms, median [min-max] | Candidate ms, median [min-max] | Delta | Candidate routes/s |
|---|---:|---:|---:|---:|---:|---:|
| empty | 1 | 0 | 249.41 [241.19-258.21] | 354.87 [351.66-365.99] | +42.3% | - |
| shared | 1 | 20,000 | 318.98 [314.65-334.64] | 429.04 [419.41-446.55] | +34.5% | 46,616 |
| shared | 8 | 160,000 | 347.21 [342.36-354.56] | 458.91 [449.20-475.38] | +32.2% | 348,654 |
| distinct | 8 | 160,000 | 691.33 [663.04-716.15] | 835.52 [753.36-860.85] | +20.9% | 191,498 |
| shared | 32 | 640,000 | 431.98 [417.14-879.47] | 548.12 [527.61-833.43] | +26.9% | 1,167,628 |
| shared | 96 | 1,920,000 | 568.00 [547.67-873.22] | 682.99 [659.27-989.77] | +20.2% | 2,811,178 |

## Session setup, resource use and live changes (medians)

| Workload | Peers | Build | All handshakes ms | UPDATE frames | CPU ms | Peak MiB | Withdraw ms | Restore ms |
|---|---:|---|---:|---:|---:|---:|---:|---:|
| empty | 1 | baseline | 226.20 | 0 | 289.1 | 37.3 | - | - |
| empty | 1 | none | 315.73 | 0 | 367.2 | 39.7 | - | - |
| empty | 1 | candidate | 327.93 | 0 | 390.6 | 39.9 | - | - |
| empty | 1 | verbose | 329.16 | 0 | 406.2 | 40.5 | - | - |
| shared | 1 | baseline | 278.02 | 56 | 359.4 | 50.8 | 15.55 | 3.19 |
| shared | 1 | none | 373.43 | 56 | 460.9 | 53.0 | 15.72 | 3.27 |
| shared | 1 | candidate | 384.34 | 56 | 484.4 | 53.3 | 14.77 | 3.14 |
| shared | 1 | verbose | 384.45 | 56 | 484.4 | 53.4 | 14.65 | 3.30 |
| shared | 8 | baseline | 286.16 | 448 | 671.9 | 59.0 | 17.59 | 4.72 |
| shared | 8 | none | 377.78 | 448 | 718.8 | 60.9 | 16.88 | 4.67 |
| shared | 8 | candidate | 390.00 | 448 | 757.8 | 61.3 | 16.87 | 4.54 |
| shared | 8 | verbose | 398.59 | 448 | 796.9 | 61.4 | 17.74 | 4.62 |
| distinct | 8 | baseline | 624.42 | 448 | 937.5 | 106.6 | 17.20 | 4.68 |
| distinct | 8 | none | 737.73 | 448 | 1140.6 | 109.6 | 17.40 | 4.55 |
| distinct | 8 | candidate | 761.76 | 448 | 1171.9 | 109.2 | 17.10 | 4.64 |
| distinct | 8 | verbose | 726.51 | 448 | 1164.1 | 109.1 | 16.98 | 4.53 |
| shared | 32 | baseline | 389.85 | 1,792 | 1445.3 | 73.9 | 21.85 | 9.92 |
| shared | 32 | none | 478.99 | 1,792 | 1351.6 | 76.0 | 23.64 | 10.99 |
| shared | 32 | candidate | 494.61 | 1,792 | 1320.3 | 80.5 | 22.20 | 11.09 |
| shared | 32 | verbose | 508.75 | 1,792 | 1718.8 | 76.5 | 22.88 | 11.40 |
| shared | 96 | baseline | 420.84 | 5,376 | 2437.5 | 77.5 | 39.59 | 26.47 |
| shared | 96 | none | 507.02 | 5,376 | 2710.9 | 79.7 | 39.54 | 28.44 |
| shared | 96 | candidate | 526.39 | 5,376 | 2710.9 | 81.2 | 40.73 | 27.41 |
| shared | 96 | verbose | 543.06 | 5,376 | 2671.9 | 79.7 | 37.73 | 23.69 |

## How to interpret these numbers

- One new sender process per trial, stderr redirected, `--commands` enabled. CSV generation, listener setup and builds are excluded. Shared peers reuse one file; distinct peers have disjoint files. Empty measures startup with no routes.
- Start immediately before launching `dotnet`. Handshake ends after the last OPEN/KEEPALIVE exchange. Delivery includes startup, CSV parsing, handshake, initial advertisements and decoding through both EOR markers on every original TCP connection. Handshake and delivery overlap across peers.
- Each receiver checks the sender identity, IPv6 negotiation, exact ordered IPv4 /32 and IPv6 /128 inventories and both markers. Frame counts exclude markers. Throughput divides total announcements by median delivery time, not just the transmission interval.
- CPU time and peak working set are for the sender only, sampled after all ready events and EORs, before live commands. CPU is cumulative across cores. Withdrawal and restoration are separate sequential waves, one IPv4 change per peer, including JSON command/reply and receiver verification. No changes are sent for empty tables.
- Both processes share a host. These are not NIC timestamps, controller convergence, sustained throughput, or proof of a regression. Inspect ranges and repeat on an idle, comparable machine. No performance threshold gates merging.

Sender DLL SHA-256 (baseline): `4B68168A3047A9F7BFF885F66A347D1918592B67F9474B88D9680B6492ABA45B`

Sender DLL SHA-256 (candidate): `76B10D9E541FFD43C102F6BEDCE097E253B49C32AD5338CCC07FD1E4B337C1D4`
