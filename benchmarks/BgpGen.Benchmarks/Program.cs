using System.Diagnostics;
using System.Globalization;
using System.Text.Json;

namespace BgpGen.Benchmarks;

/// <summary>
/// Runs the same loopback receiver against two independently built BgpGen CLIs.
/// </summary>
internal static class Program
{
    /// <summary>
    /// Rotates launch order to reduce warm-cache and scheduling bias.
    /// </summary>
    /// <param name="args">Baseline DLL, candidate DLL, output directory, revision labels, run count, routes per family and profile.</param>
    /// <returns>Zero only after all trials have been verified and reported.</returns>
    public static async Task<int> Main(string[] args)
    {
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
        if (args.Length is not (8 or 9) || (args.Length == 9 && args[8] is not ("paired" or "logging")) ||
            !int.TryParse(args[5], out int runs) || runs is < 1 or > 30 ||
            !int.TryParse(args[6], out int routes) || routes is < 1 or > 65536 || args[7] is not ("quick" or "full"))
        {
            Console.Error.WriteLine("Usage: BgpGen.Benchmarks <base.dll> <candidate.dll> <output> <base-label> <candidate-label> <runs> <routes-per-family> quick|full [paired|logging]");
            return 2;
        }

        var output = Directory.CreateDirectory(args[2]);
        var binaries = new[] { Path.GetFullPath(args[0]), Path.GetFullPath(args[1]) };
        var scenarios = new List<Scenario>
        {
            new(1, 0, false),
            new(1, routes, false),
            new(8, routes, false),
            new(8, routes, true),
            new(32, routes, false),
        };
        if (args[7] == "full")
        {
            scenarios.Add(new(96, routes, false));
        }

        var samples = new List<Sample>();
        bool logging = args.Length == 9 && args[8] == "logging";
        string[] variants = logging ? ["baseline", "none", "candidate", "verbose"] : ["baseline", "candidate"];
        using var stop = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            stop.Cancel();
        };
        var temp = Directory.CreateTempSubdirectory("bgpgen-benchmark-");
        try
        {
            foreach (var scenario in scenarios)
            {
                Console.WriteLine($"{scenario.Name}: {scenario.Peers} peers, {scenario.PerFamily * 2:N0} routes/peer");
                var datasets = scenario.WriteDatasets(temp.FullName);
                for (int round = 0; round <= runs; round++)
                {
                    for (int position = 0; position < variants.Length; position++)
                    {
                        int side = (round + position + variants.Length - 1) % variants.Length;
                        stop.Token.ThrowIfCancellationRequested();
                        var sample = await RunAsync(scenario, datasets, binaries[side == 0 ? 0 : 1], variants[side],
                            round, temp.FullName, stop.Token);
                        if (round != 0)
                        {
                            samples.Add(sample);
                            Console.WriteLine($"  {round,2} {sample.Side,-9} {sample.DeliveryMs,9:F1} ms, {sample.Frames:N0} UPDATEs");
                        }
                    }
                }
            }
            var startup = logging ? await MeasureStartupAsync(binaries, runs, stop.Token) : [];
            Report.Write(output.FullName, args[3], args[4], binaries, runs, samples, startup);
            return 0;
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    /// <summary>
    /// Times complete redirected CLI invocations without opening a BGP session.
    /// </summary>
    /// <param name="binaries">Baseline and candidate DLLs. The original CLI has no version switch.</param>
    /// <param name="runs">Measured rounds following one warm-up.</param>
    /// <param name="token">Experiment cancellation.</param>
    /// <returns>Successful process launch-to-exit timings.</returns>
    private static async Task<List<StartupSample>> MeasureStartupAsync(string[] binaries, int runs, CancellationToken token)
    {
        var samples = new List<StartupSample>();
        var requests = new[] { ("baseline", "--help"), ("candidate", "--help"), ("candidate", "--version") };
        for (int round = 0; round <= runs; round++)
        {
            for (int i = 0; i < requests.Length; i++)
            {
                var (side, option) = requests[(i + round) % requests.Length];
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
                deadline.CancelAfter(TimeSpan.FromSeconds(15));
                var info = new ProcessStartInfo("dotnet")
                {
                    ArgumentList = { binaries[side == "baseline" ? 0 : 1], option },
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                };
                long start = Stopwatch.GetTimestamp();
                using var process = Process.Start(info) ?? throw new InvalidOperationException("Cannot launch dotnet.");
                try
                {
                    var stdout = process.StandardOutput.ReadToEndAsync(deadline.Token);
                    var stderr = process.StandardError.ReadToEndAsync(deadline.Token);
                    await process.WaitForExitAsync(deadline.Token);
                    double elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                    var text = await stdout;
                    var error = await stderr;
                    if (process.ExitCode != 0 || error.Length != 0 ||
                        !text.Contains(option == "--help" ? "--config" : "BgpGen ", StringComparison.Ordinal))
                    {
                        throw new InvalidDataException($"{side} {option} failed: {error} {text}");
                    }
                    if (round != 0)
                    {
                        samples.Add(new StartupSample(side, option, round, elapsed));
                    }
                }
                finally
                {
                    if (!process.HasExited)
                    {
                        process.Kill();
                        await process.WaitForExitAsync();
                    }
                }
            }
        }
        return samples;
    }

    /// <summary>
    /// Launches one fresh sender after staging fixtures. The deadline includes live changes.
    /// </summary>
    /// <param name="scenario">Workload shape.</param>
    /// <param name="datasets">Prebuilt route CSV paths.</param>
    /// <param name="binary">Absolute path to the sender assembly.</param>
    /// <param name="side">Comparison label.</param>
    /// <param name="round">Zero for the discarded warm-up pair.</param>
    /// <param name="directory">Private workspace for this invocation.</param>
    /// <param name="token">Cancellation of the experiment.</param>
    /// <returns>Timing and sender resource observations.</returns>
    private static async Task<Sample> RunAsync(Scenario scenario, string[] datasets, string binary, string side,
        int round, string directory, CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromMinutes(2));
        var peers = new List<Receiver>();
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo("dotnet")
            {
                ArgumentList = { binary, "--config", "peers.json", "--commands" },
                WorkingDirectory = directory,
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            },
        };
        if (side == "none")
        {
            process.StartInfo.ArgumentList.Add("--log-level");
            process.StartInfo.ArgumentList.Add("none");
        }
        else if (side == "verbose")
        {
            process.StartInfo.ArgumentList.Add("--verbose");
        }
        try
        {
            for (int i = 0; i < scenario.Peers; i++)
            {
                peers.Add(new Receiver(i, scenario.Distinct ? i : 0));
            }
            var config = peers.Select(peer =>
            {
                return new
                {
                    name = peer.Name, routes = datasets[peer.Dataset], localAddress = "127.0.0.1", listenPort = 0,
                    peerAddress = peer.Endpoint.Address.ToString(), peerPort = peer.Endpoint.Port,
                    localAs = 64512, peerAs = 64513, routerId = peer.RouterId.ToString(), holdTimeSeconds = 0,
                    capabilities = new[] { "ipv6-unicast" }, endOfRib = new { ipv4DelaySeconds = 0, ipv6DelaySeconds = 0 },
                };
            });
            File.WriteAllText(Path.Combine(directory, "peers.json"), JsonSerializer.Serialize(config));
            var start = Stopwatch.GetTimestamp();
            process.Start();
            var errors = process.StandardError.ReadToEndAsync();
            bool verified = false;
            try
            {
                var deliveries = peers.Select(peer =>
                {
                    return peer.ReceiveAsync(start, scenario.PerFamily, deadline.Token);
                }).ToArray();
                var sessions = new Dictionary<string, string>(StringComparer.Ordinal);
                while (sessions.Count < peers.Count)
                {
                    var ready = await ReadReplyAsync(process, deadline.Token);
                    if (ready.GetProperty("event").GetString() != "ready")
                    {
                        throw new InvalidDataException("Expected ready before sending live commands.");
                    }
                    sessions.Add(ready.GetProperty("peer").GetString() ?? throw new InvalidDataException("Missing peer."),
                        ready.GetProperty("session").GetString() ?? throw new InvalidDataException("Missing session."));
                }

                var results = await Task.WhenAll(deliveries);
                if (sessions.Values.Distinct(StringComparer.Ordinal).Count() != peers.Count ||
                    !sessions.Keys.ToHashSet().SetEquals(from peer in peers select peer.Name))
                {
                    throw new InvalidDataException("Expected one unique ready session for each configured peer.");
                }
                process.Refresh();
                double cpu = process.TotalProcessorTime.TotalMilliseconds;
                double memory = process.PeakWorkingSet64 / 1048576d;
                double withdraw = 0, announce = 0;
                if (scenario.PerFamily > 0)
                {
                    withdraw = await ChangeAsync(false);
                    announce = await ChangeAsync(true);
                }
                var sample = new Sample(scenario, side, round, (from r in results select r.HandshakeMs).Max(),
                    (from r in results select r.DeliveryMs).Max(), (from r in results select r.Frames).Sum(),
                    cpu, memory, withdraw, announce);
                verified = true;
                return sample;

                async Task<double> ChangeAsync(bool announceRoute)
                {
                    var changeStart = Stopwatch.GetTimestamp();
                    foreach (var peer in peers)
                    {
                        string session = sessions[peer.Name];
                        var command = peer.Command(session, announceRoute);
                        await process.StandardInput.WriteLineAsync(command.AsMemory(), deadline.Token);
                        var reply = await ReadReplyAsync(process, deadline.Token);
                        if (reply.GetProperty("status").GetString() != "written" || reply.GetProperty("session").GetString() != session ||
                            reply.GetProperty("id").GetString() != peer.Name)
                        {
                            throw new InvalidDataException($"Command failed: {reply}");
                        }
                        await peer.VerifyChangeAsync(announceRoute, deadline.Token);
                    }
                    return Stopwatch.GetElapsedTime(changeStart).TotalMilliseconds;
                }
            }
            finally
            {
                await deadline.CancelAsync();
                if (!process.HasExited)
                {
                    process.Kill();
                }
                await process.WaitForExitAsync();
                string log = await errors;
                if (!verified)
                {
                    Console.Error.WriteLine($"{scenario.Name}, {scenario.Peers} peers, {side} round {round} failed. Sender stderr:\n{log}");
                }
                else if ((side == "none" && log.Length != 0) ||
                    (side == "verbose" && !log.Contains(" DEBUG ", StringComparison.Ordinal)))
                {
                    throw new InvalidDataException($"Unexpected diagnostics for {side}: {log}");
                }
            }
        }
        finally
        {
            foreach (var peer in peers)
            {
                peer.Dispose();
            }
        }
    }

    /// <summary>
    /// Reads one live-command JSON event, failing on premature sender termination.
    /// </summary>
    /// <param name="process">Sender under test.</param>
    /// <param name="token">Trial deadline.</param>
    /// <returns>Parsed JSON object.</returns>
    private static async Task<JsonElement> ReadReplyAsync(Process process, CancellationToken token)
    {
        string line = await process.StandardOutput.ReadLineAsync(token) ??
            throw new EndOfStreamException("Sender exited before command completion.");
        return JsonSerializer.Deserialize<JsonElement>(line);
    }
}

/// <summary>
/// Deterministic dual-stack input shared by all peers or partitioned by peer.
/// </summary>
/// <param name="Peers">Concurrent sessions in one sender process.</param>
/// <param name="PerFamily">Host prefixes per family per peer.</param>
/// <param name="Distinct">Use disjoint per-peer files instead of one shared snapshot.</param>
internal sealed record Scenario(int Peers, int PerFamily, bool Distinct)
{
    /// <summary>
    /// Gets the short workload name used in both reports.
    /// </summary>
    internal string Name
    {
        get
        {
            return PerFamily == 0 ? "empty" : Distinct ? "distinct" : "shared";
        }
    }

    /// <summary>
    /// Generates the same set of routes for both sides outside the measured interval.
    /// </summary>
    /// <param name="directory">Private workload directory.</param>
    /// <returns>One file per dataset.</returns>
    internal string[] WriteDatasets(string directory)
    {
        var paths = new string[Distinct ? Peers : 1];
        for (int d = 0; d < paths.Length; d++)
        {
            paths[d] = $"routes-{d}.csv";
            using var csv = new StreamWriter(Path.Combine(directory, paths[d]));
            csv.WriteLine("prefix,next_hop,as_path,origin");
            for (int i = 0; i < PerFamily; i++)
            {
                csv.WriteLine($"10.{d}.{i >> 8}.{i & 255}/32,192.0.2.1,64512,igp");
            }
            for (int i = 0; i < PerFamily; i++)
            {
                csv.WriteLine($"2001:db8:{d:x}::{i:x}/128,2001:db8::1,64512,igp");
            }
        }
        return paths;
    }
}
