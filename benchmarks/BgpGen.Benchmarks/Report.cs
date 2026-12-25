using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace BgpGen.Benchmarks;

/// <summary>
/// One verified cold launch. Timings are milliseconds; working set is MiB.
/// </summary>
internal sealed record Sample(Scenario Scenario, string Side, int Round, double HandshakeMs, double DeliveryMs,
    int Frames, double CpuMs, double PeakMiB, double WithdrawMs, double AnnounceMs);

/// <summary>
/// Timing for one standalone help or version invocation.
/// </summary>
internal sealed record StartupSample(string Side, string Option, int Round, double ElapsedMs);

/// <summary>
/// Produces a human-readable comparison and raw, invariant-culture observations.
/// </summary>
internal static class Report
{
    /// <summary>
    /// Writes only completed comparisons. Input labels identify the source, hashes identify the sender DLLs.
    /// </summary>
    /// <param name="directory">Destination folder.</param>
    /// <param name="baseline">Baseline revision.</param>
    /// <param name="candidate">Working tree or candidate revision.</param>
    /// <param name="binaries">Baseline and candidate assemblies.</param>
    /// <param name="runs">Measured trials per side.</param>
    /// <param name="samples">Verified observations in execution order.</param>
    /// <param name="startup">Standalone process timings for logging comparisons only.</param>
    internal static void Write(string directory, string baseline, string candidate, string[] binaries, int runs,
        List<Sample> samples, List<StartupSample> startup)
    {
        using var csv = new StreamWriter(Path.Combine(directory, "samples.csv"));
        csv.WriteLine("scenario,peers,routesPerFamilyPerPeer,side,round,handshakeMs,deliveryMs,updateFrames,cpuMs,peakWorkingSetMiB,withdrawWaveMs,announceWaveMs");
        foreach (var s in samples)
        {
            csv.WriteLine($"{s.Scenario.Name},{s.Scenario.Peers},{s.Scenario.PerFamily},{s.Side},{s.Round},{s.HandshakeMs:F4},{s.DeliveryMs:F4},{s.Frames},{s.CpuMs:F4},{s.PeakMiB:F4},{s.WithdrawMs:F4},{s.AnnounceMs:F4}");
        }

        using var md = new StreamWriter(Path.Combine(directory, "report.md"));
        md.WriteLine("# BgpGen loopback comparison");
        md.WriteLine();
        md.WriteLine($"{DateTimeOffset.UtcNow:yyyy-MM-dd HH:mm} UTC | {RuntimeInformation.OSDescription} {RuntimeInformation.ProcessArchitecture} | {Environment.ProcessorCount} logical CPUs available | .NET {Environment.Version} | Release");
        md.WriteLine();
        md.WriteLine($"- Baseline: `{baseline}`");
        md.WriteLine($"- Candidate: `{candidate}`");
        md.WriteLine($"- Measured launches per variant per workload: {runs}. One extra warm-up per variant discarded. Order rotates by round.");
        md.WriteLine($"- IPv4 and IPv6 routes per nonempty peer: {(from s in samples select s.Scenario.PerFamily).Max():N0} each.");
        md.WriteLine($"- All {samples.Count} measured launches passed receiver-side verification. Positive elapsed-time deltas mean slower.");
        if (startup.Count != 0)
        {
            WriteLogging(directory, md, samples, startup);
        }
        md.WriteLine();
        md.WriteLine("## Launch to last receiver's End-of-RIB");
        md.WriteLine();
        md.WriteLine("| Workload | Peers | Total announcements | Baseline ms, median [min-max] | Candidate ms, median [min-max] | Delta | Candidate routes/s |");
        md.WriteLine("|---|---:|---:|---:|---:|---:|---:|");
        var details = new List<string>();
        foreach (var workload in from sample in samples group sample by sample.Scenario)
        {
            var scenario = workload.Key;
            int total = scenario.Peers * scenario.PerFamily * 2;
            var before = (from s in workload where s.Side == "baseline" orderby s.DeliveryMs select s.DeliveryMs).ToArray();
            var after = (from s in workload where s.Side == "candidate" orderby s.DeliveryMs select s.DeliveryMs).ToArray();
            double delta = 100 * (Median(after) / Median(before) - 1);
            string rate = total == 0 ? "-" : (total * 1000 / Median(after)).ToString("N0");
            md.WriteLine($"| {scenario.Name} | {scenario.Peers} | {total:N0} | {Range(before)} | {Range(after)} | {delta:+0.0;-0.0;0.0}% | {rate} |");
            foreach (var side in from sample in workload group sample by sample.Side)
            {
                var handshake = Median(from s in side select s.HandshakeMs);
                var frames = Median(from s in side select (double)s.Frames);
                var cpu = Median(from s in side select s.CpuMs);
                var memory = Median(from s in side select s.PeakMiB);
                var live = total == 0 ? "- | -" : $"{Median(from s in side select s.WithdrawMs):F2} | {Median(from s in side select s.AnnounceMs):F2}";
                details.Add($"| {scenario.Name} | {scenario.Peers} | {side.Key} | {handshake:F2} | {frames:N0} | {cpu:F1} | {memory:F1} | {live} |");
            }
        }
        md.WriteLine();
        md.WriteLine("## Session setup, resource use and live changes (medians)");
        md.WriteLine();
        md.WriteLine("| Workload | Peers | Build | All handshakes ms | UPDATE frames | CPU ms | Peak MiB | Withdraw ms | Restore ms |");
        md.WriteLine("|---|---:|---|---:|---:|---:|---:|---:|---:|");
        foreach (string row in details)
        {
            md.WriteLine(row);
        }
        md.WriteLine();
        md.WriteLine("""
            ## How to interpret these numbers

            - One new sender process per trial, stderr redirected, `--commands` enabled. CSV generation, listener setup and builds are excluded. Shared peers reuse one file; distinct peers have disjoint files. Empty measures startup with no routes.
            - Start immediately before launching `dotnet`. Handshake ends after the last OPEN/KEEPALIVE exchange. Delivery includes startup, CSV parsing, handshake, initial advertisements and decoding through both EOR markers on every original TCP connection. Handshake and delivery overlap across peers.
            - Each receiver checks the sender identity, IPv6 negotiation, exact ordered IPv4 /32 and IPv6 /128 inventories and both markers. Frame counts exclude markers. Throughput divides total announcements by median delivery time, not just the transmission interval.
            - CPU time and peak working set are for the sender only, sampled after all ready events and EORs, before live commands. CPU is cumulative across cores. Withdrawal and restoration are separate sequential waves, one IPv4 change per peer, including JSON command/reply and receiver verification. No changes are sent for empty tables.
            - Both processes share a host. These are not NIC timestamps, controller convergence, sustained throughput, or proof of a regression. Inspect ranges and repeat on an idle, comparable machine. No performance threshold gates merging.
            """);
        md.WriteLine();
        md.WriteLine($"Sender DLL SHA-256 (baseline): `{Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(binaries[0])))}`");
        md.WriteLine();
        md.WriteLine($"Sender DLL SHA-256 (candidate): `{Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(binaries[1])))}`");
    }

    /// <summary>
    /// Compares logging modes within the same candidate independently of the base revision.
    /// </summary>
    /// <param name="directory">Output directory for raw CLI timings.</param>
    /// <param name="md">Markdown report.</param>
    /// <param name="samples">Four-way loopback observations.</param>
    /// <param name="startup">Standalone command timings.</param>
    private static void WriteLogging(string directory, TextWriter md, List<Sample> samples, List<StartupSample> startup)
    {
        md.WriteLine();
        md.WriteLine("## Logging comparison: launch to final EOR (ms)");
        md.WriteLine();
        md.WriteLine("Baseline uses its original defaults. The same candidate DLL is launched with `--log-level none` (NullLogger), no flag (Information, labeled candidate), or `--verbose` (Debug). Ranges are observed min-max. Deltas subtract medians. This does not time interactive terminal rendering.");
        md.WriteLine();
        md.WriteLine("| Workload | Peers | Baseline | None | Info | Verbose | None - base | Info - none | Verbose - info |");
        md.WriteLine("|---|---:|---:|---:|---:|---:|---:|---:|---:|");
        foreach (var workload in from sample in samples group sample by sample.Scenario)
        {
            double[] Times(string side)
            {
                return (from s in workload where s.Side == side orderby s.DeliveryMs select s.DeliveryMs).ToArray();
            }

            var original = Times("baseline");
            var none = Times("none");
            var info = Times("candidate");
            var verbose = Times("verbose");
            md.WriteLine($"| {workload.Key.Name} | {workload.Key.Peers} | {Range(original)} | {Range(none)} | {Range(info)} | {Range(verbose)} | {Median(none) - Median(original):F2} | {Median(info) - Median(none):F2} | {Median(verbose) - Median(info):F2} |");
        }

        using var csv = new StreamWriter(Path.Combine(directory, "startup.csv"));
        csv.WriteLine("side,option,round,elapsedMs");
        foreach (var s in startup)
        {
            csv.WriteLine($"{s.Side},{s.Option},{s.Round},{s.ElapsedMs:F4}");
        }
        md.WriteLine();
        md.WriteLine("## Standalone CLI: launch to exit (ms)");
        md.WriteLine();
        md.WriteLine("Both streams are redirected. No BGP sessions. Only the candidate is tested for `--version`.");
        md.WriteLine();
        md.WriteLine("| Build | Option | Median [min-max] |");
        md.WriteLine("|---|---|---:|");
        foreach (var series in from s in startup group s by (s.Side, s.Option))
        {
            var values = (from s in series orderby s.ElapsedMs select s.ElapsedMs).ToArray();
            md.WriteLine($"| {series.Key.Side} | `{series.Key.Option}` | {Range(values)} |");
        }
    }

    /// <summary>
    /// Formats the median and observed range for a sorted sample.
    /// </summary>
    /// <param name="values">Ordered elapsed times.</param>
    /// <returns>Milliseconds with min and max.</returns>
    private static string Range(double[] values)
    {
        return $"{Median(values):F2} [{values[0]:F2}-{values[^1]:F2}]";
    }

    /// <summary>
    /// Calculates the middle value or the mean of both middle values.
    /// </summary>
    /// <param name="values">Nonempty measured series.</param>
    /// <returns>Sample median.</returns>
    private static double Median(IEnumerable<double> values)
    {
        var sorted = values.Order().ToArray();
        return (sorted[(sorted.Length - 1) / 2] + sorted[sorted.Length / 2]) / 2;
    }
}
