# BgpGen loopback comparison

2026-12-25 11:11 UTC | Ubuntu 26.04.1 LTS X64 | 16 logical CPUs available | .NET 10.0.16 | Release

- Baseline: `327890466b7c81b404cc54232f32f1e3ec18af13`
- Candidate: `327890466b7c81b404cc54232f32f1e3ec18af13 + local changes`
- Measured launches per variant per workload: 8. One extra warm-up per variant discarded. Order rotates by round.
- IPv4 and IPv6 routes per nonempty peer: 10,000 each.
- All 192 measured launches passed receiver-side verification. Positive elapsed-time deltas mean slower.

## Logging comparison: launch to final EOR (ms)

Baseline uses its original defaults. The same candidate DLL is launched with `--log-level none` (NullLogger), no flag (Information, labeled candidate), or `--verbose` (Debug). Ranges are observed min-max. Deltas subtract medians. This does not time interactive terminal rendering.

| Workload | Peers | Baseline | None | Info | Verbose | None - base | Info - none | Verbose - info |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| empty | 1 | 237.12 [231.27-262.37] | 312.99 [306.62-342.63] | 348.91 [330.54-367.89] | 346.97 [327.40-355.34] | 75.87 | 35.92 | -1.94 |
| shared | 1 | 334.80 [322.70-344.26] | 421.84 [412.58-438.64] | 437.48 [423.46-453.71] | 441.68 [428.09-458.92] | 87.04 | 15.63 | 4.20 |
| shared | 8 | 367.03 [358.72-376.75] | 448.99 [445.31-462.62] | 467.09 [462.91-481.29] | 472.62 [457.85-493.59] | 81.96 | 18.10 | 5.53 |
| distinct | 8 | 784.39 [745.10-1135.75] | 939.63 [895.49-1170.02] | 936.30 [859.10-1000.74] | 927.59 [844.67-989.05] | 155.23 | -3.33 | -8.71 |
| shared | 32 | 454.24 [438.75-475.53] | 541.82 [527.24-619.85] | 584.61 [550.67-647.64] | 578.65 [554.96-637.18] | 87.58 | 42.79 | -5.96 |
| shared | 96 | 620.18 [563.09-887.83] | 700.57 [655.86-801.62] | 738.83 [676.32-895.27] | 705.51 [677.09-886.60] | 80.39 | 38.26 | -33.33 |

## Standalone CLI: launch to exit (ms)

Both streams are redirected. No BGP sessions. Only the candidate is tested for `--version`.

| Build | Option | Median [min-max] |
|---|---|---:|
| candidate | `--help` | 238.77 [228.92-268.04] |
| candidate | `--version` | 175.74 [164.15-200.54] |
| baseline | `--help` | 41.65 [36.54-47.96] |

## Launch to last receiver's End-of-RIB

| Workload | Peers | Total announcements | Baseline ms, median [min-max] | Candidate ms, median [min-max] | Delta | Candidate routes/s |
|---|---:|---:|---:|---:|---:|---:|
| empty | 1 | 0 | 237.12 [231.27-262.37] | 348.91 [330.54-367.89] | +47.1% | - |
| shared | 1 | 20,000 | 334.80 [322.70-344.26] | 437.48 [423.46-453.71] | +30.7% | 45,717 |
| shared | 8 | 160,000 | 367.03 [358.72-376.75] | 467.09 [462.91-481.29] | +27.3% | 342,548 |
| distinct | 8 | 160,000 | 784.39 [745.10-1135.75] | 936.30 [859.10-1000.74] | +19.4% | 170,886 |
| shared | 32 | 640,000 | 454.24 [438.75-475.53] | 584.61 [550.67-647.64] | +28.7% | 1,094,754 |
| shared | 96 | 1,920,000 | 620.18 [563.09-887.83] | 738.83 [676.32-895.27] | +19.1% | 2,598,698 |

## Session setup, resource use and live changes (medians)

| Workload | Peers | Build | All handshakes ms | UPDATE frames | CPU ms | Peak MiB | Withdraw ms | Restore ms |
|---|---:|---|---:|---:|---:|---:|---:|---:|
| empty | 1 | baseline | 192.50 | 0 | 255.0 | 36.8 | - | - |
| empty | 1 | none | 270.28 | 0 | 330.0 | 39.4 | - | - |
| empty | 1 | candidate | 305.25 | 0 | 375.0 | 39.9 | - | - |
| empty | 1 | verbose | 303.65 | 0 | 375.0 | 40.2 | - | - |
| shared | 1 | baseline | 253.73 | 56 | 350.0 | 49.5 | 15.96 | 3.64 |
| shared | 1 | none | 341.89 | 56 | 430.0 | 52.0 | 16.04 | 3.48 |
| shared | 1 | candidate | 357.18 | 56 | 450.0 | 52.5 | 16.05 | 3.39 |
| shared | 1 | verbose | 355.72 | 56 | 460.0 | 52.6 | 15.66 | 3.61 |
| shared | 8 | baseline | 262.37 | 448 | 650.0 | 57.6 | 18.91 | 5.96 |
| shared | 8 | none | 344.98 | 448 | 730.0 | 59.8 | 20.05 | 5.80 |
| shared | 8 | candidate | 357.42 | 448 | 775.0 | 60.5 | 19.05 | 5.99 |
| shared | 8 | verbose | 361.34 | 448 | 785.0 | 60.5 | 19.05 | 6.05 |
| distinct | 8 | baseline | 675.36 | 448 | 1215.0 | 100.9 | 21.04 | 6.77 |
| distinct | 8 | none | 828.85 | 448 | 1425.0 | 103.5 | 20.81 | 6.54 |
| distinct | 8 | candidate | 815.98 | 448 | 1420.0 | 102.8 | 19.76 | 6.13 |
| distinct | 8 | verbose | 814.38 | 448 | 1450.0 | 103.3 | 20.50 | 6.03 |
| shared | 32 | baseline | 369.23 | 1,792 | 1460.0 | 72.5 | 29.91 | 44.30 |
| shared | 32 | none | 460.82 | 1,792 | 1615.0 | 74.9 | 29.71 | 46.75 |
| shared | 32 | candidate | 496.45 | 1,792 | 1800.0 | 75.5 | 28.92 | 44.53 |
| shared | 32 | verbose | 494.79 | 1,792 | 1755.0 | 75.6 | 28.65 | 44.61 |
| shared | 96 | baseline | 404.59 | 5,376 | 3270.0 | 78.9 | 57.37 | 48.69 |
| shared | 96 | none | 492.79 | 5,376 | 3415.0 | 81.5 | 56.55 | 50.09 |
| shared | 96 | candidate | 530.78 | 5,376 | 3375.0 | 78.6 | 55.93 | 49.02 |
| shared | 96 | verbose | 500.52 | 5,376 | 3130.0 | 82.2 | 61.02 | 49.04 |

## How to interpret these numbers

- One new sender process per trial, stderr redirected, `--commands` enabled. CSV generation, listener setup and builds are excluded. Shared peers reuse one file; distinct peers have disjoint files. Empty measures startup with no routes.
- Start immediately before launching `dotnet`. Handshake ends after the last OPEN/KEEPALIVE exchange. Delivery includes startup, CSV parsing, handshake, initial advertisements and decoding through both EOR markers on every original TCP connection. Handshake and delivery overlap across peers.
- Each receiver checks the sender identity, IPv6 negotiation, exact ordered IPv4 /32 and IPv6 /128 inventories and both markers. Frame counts exclude markers. Throughput divides total announcements by median delivery time, not just the transmission interval.
- CPU time and peak working set are for the sender only, sampled after all ready events and EORs, before live commands. CPU is cumulative across cores. Withdrawal and restoration are separate sequential waves, one IPv4 change per peer, including JSON command/reply and receiver verification. No changes are sent for empty tables.
- Both processes share a host. These are not NIC timestamps, controller convergence, sustained throughput, or proof of a regression. Inspect ranges and repeat on an idle, comparable machine. No performance threshold gates merging.

Sender DLL SHA-256 (baseline): `D2A52B0D4A4A614A04ECB4B522A69BDC1B20C7C9BB221B58C232E79808C397B3`

Sender DLL SHA-256 (candidate): `785BEB04A52A4238804E586A28F11CA0356507241105BD541FCF157FC041A1AE`
