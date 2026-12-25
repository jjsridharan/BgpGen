# BgpGen loopback comparison

2026-12-25 10:10 UTC | Microsoft Windows 10.0.26300 X64 | 16 logical CPUs available | .NET 10.0.16 | Release

- Baseline: `327890466b7c81b404cc54232f32f1e3ec18af13`
- Candidate: `327890466b7c81b404cc54232f32f1e3ec18af13 + local changes`
- Measured launches per side per workload: 6. One extra warm-up per side discarded. Order alternates by round.
- IPv4 and IPv6 routes per nonempty peer: 10,000 each.
- All 72 measured launches passed receiver-side verification. Positive elapsed-time deltas mean slower.

## Launch to last receiver's End-of-RIB

| Workload | Peers | Total announcements | Baseline ms, median [min-max] | Candidate ms, median [min-max] | Delta | Candidate routes/s |
|---|---:|---:|---:|---:|---:|---:|
| empty | 1 | 0 | 249.62 [243.33-257.51] | 355.46 [348.66-359.58] | +42.4% | - |
| shared | 1 | 20,000 | 318.12 [315.39-326.64] | 427.99 [423.06-431.38] | +34.5% | 46,730 |
| shared | 8 | 160,000 | 344.71 [341.19-350.65] | 453.40 [450.26-469.94] | +31.5% | 352,886 |
| distinct | 8 | 160,000 | 720.48 [650.91-776.88] | 822.82 [792.83-855.93] | +14.2% | 194,452 |
| shared | 32 | 640,000 | 420.77 [415.79-430.14] | 530.12 [524.03-826.34] | +26.0% | 1,207,265 |
| shared | 96 | 1,920,000 | 539.27 [531.65-823.87] | 648.70 [631.34-670.48] | +20.3% | 2,959,748 |

## Session setup, resource use and live changes (medians)

| Workload | Peers | Build | All handshakes ms | UPDATE frames | CPU ms | Peak MiB | Withdraw ms | Restore ms |
|---|---:|---|---:|---:|---:|---:|---:|---:|
| empty | 1 | baseline | 227.11 | 0 | 265.6 | 37.2 | - | - |
| empty | 1 | candidate | 328.88 | 0 | 382.8 | 40.0 | - | - |
| shared | 1 | baseline | 278.23 | 56 | 351.6 | 50.9 | 15.51 | 3.17 |
| shared | 1 | candidate | 384.94 | 56 | 468.8 | 53.4 | 15.22 | 3.17 |
| shared | 8 | baseline | 283.55 | 448 | 632.8 | 58.8 | 17.34 | 4.69 |
| shared | 8 | candidate | 385.76 | 448 | 718.8 | 61.2 | 16.97 | 4.55 |
| distinct | 8 | baseline | 655.71 | 448 | 1054.7 | 106.7 | 16.97 | 4.48 |
| distinct | 8 | candidate | 751.07 | 448 | 1265.6 | 109.7 | 16.93 | 4.90 |
| shared | 32 | baseline | 380.35 | 1,792 | 1218.8 | 73.9 | 22.06 | 9.44 |
| shared | 32 | candidate | 484.27 | 1,792 | 1460.9 | 76.5 | 22.79 | 9.98 |
| shared | 96 | baseline | 394.11 | 5,376 | 2312.5 | 77.6 | 35.14 | 24.01 |
| shared | 96 | candidate | 504.39 | 5,376 | 2578.1 | 82.6 | 34.39 | 24.35 |

## How to interpret these numbers

- One new sender process per trial, default logging redirected, `--commands` enabled. CSV generation, listener setup and builds are excluded. Shared peers reuse one file; distinct peers have disjoint files. Empty measures startup with no routes.
- Start immediately before launching `dotnet`. Handshake ends after the last OPEN/KEEPALIVE exchange. Delivery includes startup, CSV parsing, handshake, initial advertisements and decoding through both EOR markers on every original TCP connection. Handshake and delivery overlap across peers.
- Each receiver checks the sender identity, IPv6 negotiation, exact ordered IPv4 /32 and IPv6 /128 inventories and both markers. Frame counts exclude markers. Throughput divides total announcements by median delivery time, not just the transmission interval.
- CPU time and peak working set are for the sender only, sampled after all ready events and EORs, before live commands. CPU is cumulative across cores. Withdrawal and restoration are separate sequential waves, one IPv4 change per peer, including JSON command/reply and receiver verification. No changes are sent for empty tables.
- Both processes share a host. These are not NIC timestamps, controller convergence, sustained throughput, or proof of a regression. Inspect ranges and repeat on an idle, comparable machine. No performance threshold gates merging.

Sender DLL SHA-256 (baseline): `D64B6AE43BC72801C3E48FFE271E07E0987877FE9D3DB818EA7A46ECAAC1DB7C`

Sender DLL SHA-256 (candidate): `76B10D9E541FFD43C102F6BEDCE097E253B49C32AD5338CCC07FD1E4B337C1D4`
