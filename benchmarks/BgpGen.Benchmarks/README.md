# BgpGen loopback benchmarks

Compare two builds on the same machine without an external controller, administrator
rights or a checkout switch. This is an end-to-end CLI benchmark, not a stopwatch
around the encoder. A successful sender write alone does not count as delivery.

**[First comparison: Windows and Ubuntu, 1 to 96 peers](reports/2026-12-25.md)**

**[Logging and CLI startup: baseline, NullLogger, Information and Debug](reports/2026-12-25-logging.md)**

## Run a comparison

Prerequisites: .NET 10 SDK, PowerShell 7.4+, Git and `tar`. Run from the repository root:

```powershell
# Same small workload as the informational PR workflow
pwsh -File ./benchmarks/BgpGen.Benchmarks/Compare.ps1 -Baseline main -Quick -Runs 4 -RoutesPerFamily 1000

# Full workload, including 96 peers and 1.92 million announcements
pwsh -File ./benchmarks/BgpGen.Benchmarks/Compare.ps1 -Baseline main -Runs 6 -RoutesPerFamily 10000

# Opt-in logging comparison plus standalone help/version timings
pwsh -File ./benchmarks/BgpGen.Benchmarks/Compare.ps1 -Baseline main -Logging -Runs 8 -RoutesPerFamily 10000
```

`-Baseline` can be any locally available, trusted Git revision that supports the
same CLI, JSON, dual-stack and EOR contracts. `main` means **local** main; fetch
and use `origin/main` to compare against remote main. For an uncommitted change
on main, use `-Baseline HEAD`. To compare a merged change, select its parent
explicitly. The candidate is always the working tree, including uncommitted
application code. Both versions are built and executed, so only use trusted
revisions on your workstation.

`-Runs` defaults to 5 (1-30); choose an even number for paired order or a
multiple of four for `-Logging`. This optional mode cycles through the base
and three invocations of one candidate DLL (`--log-level none`, default,
`--verbose`). It also writes `startup.csv` with standalone `--help` on both
builds and `--version` on the candidate. All output is redirected, so this
does not measure the cost of drawing a terminal. Use a different `-Output`
directory for each experiment to keep results together.
`-RoutesPerFamily` defaults to 10,000 (1-65,536). `-Quick` omits 96 peers;
set the route count separately. The harness only binds to IPv4 loopback,
using distinct `127.0.0.x` addresses and dynamic ports. All routes are synthetic.

On success, `results/report.md` and `results/samples.csv` are replaced. These
scratch results are ignored by Git. For a durable comparison, pass a new folder:

```powershell
pwsh -File ./benchmarks/BgpGen.Benchmarks/Compare.ps1 -Baseline HEAD -Runs 6 -Output ./benchmarks/BgpGen.Benchmarks/reports/my-experiment
```

## What gets measured

1. [Compare.ps1](Compare.ps1) exports the baseline into a temporary directory,
   publishes both Release DLLs and builds one receiver harness. It uses separate
   output paths so an interactive speaker can stay open.
2. [Program.cs](Program.cs) stages CSVs and endpoints before each timed launch.
   Each workload has an unmeasured warm-up pair. Every measured round starts a
   fresh    process per variant, rotating which version starts first. The filesystem
   cache is not flushed. The default paired mode uses `--commands` and redirected default diagnostics:
   this includes normal CLI startup costs and works on versions predating
   `--log-level`. It is not a comparison of logging enabled vs. disabled.
3. [Receiver.cs](Receiver.cs) accepts one eBGP session per configured peer. It
   checks the expected AS, router ID, IPv6 capability, ordered IPv4 and IPv6
   inventories and both End-of-RIB markers. The same receiver code measures both
   builds. It checks prefixes, not every path attribute; keep the wire tests.
4. For nonempty tables the driver then withdraws one known IPv4 prefix per
   connection and restores it. Each operation waits for the correct session and
   command acknowledgment **and** the expected UPDATE on that peer. These waves
   are sequential, not simultaneous. They include IPC and first-command costs.
5. [Report.cs](Report.cs) emits per-launch CSV data and median comparisons. A
   missing session, invalid route, wrong response or two-minute trial deadline
   fails the run rather than reporting a fast but incomplete result. Empty-table
   live timings are recorded as zero in CSV and shown as `-` in Markdown.

Compare matching scenarios on the same OS and hardware. Prefer medians and
ranges over individual trials. Throughput includes startup; the interval after
the last handshake is **not** pure replay time, because earlier peers can
already be receiving UPDATEs. Sender CPU and peak working set exclude the
receiver and are sampled before the live waves. Neither process is isolated
from scheduler load, GC or other work on the host.

## Pull requests

The [informational workflow](../../.github/workflows/benchmarks.yml) compares
the event's base SHA with GitHub's PR merge result on one Ubuntu runner.
It writes the report to the job summary and uploads both files for 14 days.
It does not post comments, grant repository write access, impose performance
thresholds or change the required `BgpGen PR check`. A benchmark error is
reported separately; do not interpret a missing report as a pass.
