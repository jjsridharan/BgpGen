using System.ComponentModel;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading.Channels;
using BgpGen.Logging;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Spectre.Console.Cli;

namespace BgpGen;

/// <summary>
/// Runs the peers in one JSON array with independent sessions and shared route-file snapshots.
/// </summary>
internal static class Program
{
    /// <summary>
    /// Runs until Ctrl+C, a startup error or fatal file I/O failure.
    /// </summary>
    /// <param name="args">CLI switches.</param>
    /// <returns>Zero for normal shutdown/help, two for usage errors, one for other failures.</returns>
    public static async Task<int> Main(string[] args)
    {
        var console = CliHelp.CreateConsole();
        if (args is ["--help" or "-h" or "help", var topic])
        {
            return CliHelp.PrintTopic(console, topic);
        }

        if (args is not ["--help" or "-h" or "help" or "--version" or "-v"] && ValidateInvocation(args) is string error)
        {
            Console.Error.WriteLine($"BgpGen: {error}");
            Console.Error.WriteLine("Run BgpGen --help for usage.");
            return 2;
        }

        var app = new CommandApp<RunCommand>();
        app.Configure(config =>
        {
            config.SetApplicationName("BgpGen");
            config.SetApplicationVersion(CliHelp.Version);
            config.Settings.Console = console;
            config.Settings.CaseSensitivity = CaseSensitivity.All;
            config.UseStrictParsing();
            config.PropagateExceptions();
            config.SetHelpProvider(new CliHelp(config.Settings));
        });

        try
        {
            return await app.RunAsync(args is ["help"] ? ["--help"] : args);
        }
        catch (CommandAppException ex)
        {
            Console.Error.WriteLine($"BgpGen: {ex.Message}");
            Console.Error.WriteLine("Run BgpGen --help for usage.");
            return 2;
        }
    }

    /// <summary>
    /// Preserves strict, separate option values where Spectre would accept duplicates,
    /// a boolean value after a switch, or its default command name as a missing file path.
    /// </summary>
    /// <param name="args">Original command-line tokens.</param>
    /// <returns>A usage error or null to continue with Spectre parsing.</returns>
    private static string? ValidateInvocation(string[] args)
    {
        if (args.Length == 0)
        {
            return "Usage: BgpGen --config <peers.json> [--commands] [--output <file>]";
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < args.Length; i++)
        {
            string option = args[i];
            if (option is not ("--commands" or "--config" or "--output" or "--verbose" or "--log-level"))
            {
                return $"Unexpected argument '{option}'.";
            }

            if (!seen.Add(option))
            {
                return $"Specify {option} only once.";
            }

            if (option is "--config" or "--output" or "--log-level" &&
                (++i == args.Length || string.IsNullOrWhiteSpace(args[i]) || args[i].StartsWith("--", StringComparison.Ordinal)))
            {
                return $"{option} requires a value.";
            }

            if (option == "--log-level" && args[i].ToLowerInvariant() is not ("debug" or "information" or "warning" or "error" or "none"))
            {
                return "Choose --log-level debug, information, warning, error or none.";
            }
        }

        if (seen.Contains("--verbose") && seen.Contains("--log-level"))
        {
            return "Use either --verbose or --log-level, not both.";
        }

        return null;
    }

    /// <summary>
    /// Declares the peer runner's options for parsing and generated help.
    /// </summary>
    internal sealed class RunSettings : CommandSettings
    {
        /// <summary>
        /// Gets the peer configuration file.
        /// </summary>
        [CommandOption("--config <FILE>", true)]
        [Description("Load one or more peers from a JSON array.")]
        public required string Config { get; init; }

        /// <summary>
        /// Gets whether to accept live JSON Lines commands.
        /// </summary>
        [CommandOption("--commands")]
        [Description("Read JSON Lines on stdin; reply on stdout.")]
        public bool Commands { get; init; }

        /// <summary>
        /// Gets the optional single-peer receive dump.
        /// </summary>
        [CommandOption("--output <FILE>")]
        [Description("Save received routes to a new CSV (one peer only).")]
        public string? Output { get; init; }

        /// <summary>
        /// Gets whether to include connection and protocol diagnostics.
        /// </summary>
        [CommandOption("--verbose")]
        [Description("Show debug diagnostics, including capabilities and EOR.")]
        public bool Verbose { get; init; }

        /// <summary>
        /// Gets the minimum severity for operational diagnostics.
        /// </summary>
        [CommandOption("--log-level <LEVEL>")]
        [Description("debug, information (default), warning, error or none.")]
        public LogLevel Level { get; init; } = LogLevel.Information;
    }

    /// <summary>
    /// Starts the configured peers after successful argument parsing.
    /// </summary>
    internal sealed class RunCommand : AsyncCommand<RunSettings>
    {
        /// <inheritdoc/>
        public override Task<int> ExecuteAsync(CommandContext context, RunSettings settings, CancellationToken cancellationToken)
        {
            return RunConfiguredAsync(settings, cancellationToken);
        }
    }

    /// <summary>
    /// Coordinates process shutdown and reports operational errors separately from usage errors.
    /// </summary>
    /// <param name="settings">Parsed CLI settings.</param>
    /// <param name="cancellationToken">Cancellation from the command host.</param>
    /// <returns>Zero on normal shutdown, one on startup or I/O failure.</returns>
    private static async Task<int> RunConfiguredAsync(RunSettings settings, CancellationToken cancellationToken)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var level = settings.Verbose ? LogLevel.Debug : settings.Level;
        ILogger<BgpPeerSessionManager> logger = level == LogLevel.None
            ? NullLogger<BgpPeerSessionManager>.Instance
            : new SpectreConsoleLogger(level);
        ConsoleCancelEventHandler cancel = (_, e) =>
        {
            e.Cancel = true;
            stop.Cancel();
        };
        Console.CancelKeyPress += cancel;
        try
        {
            await RunAsync(Path.GetFullPath(settings.Config), settings.Commands, settings.Output, stop, logger);
            return 0;
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            return 0;
        }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidDataException or UnauthorizedAccessException or SocketException or ArgumentException)
        {
            // Even a silent benchmark must explain why the process is exiting unsuccessfully.
            if (level == LogLevel.None)
            {
                Console.Error.WriteLine($"BgpGen: {ex.Message}");
            }
            else
            {
                BgpLog.Fatal(logger, ex.Message);
            }
            return 1;
        }
        finally
        {
            Console.CancelKeyPress -= cancel;
        }
    }

    /// <summary>
    /// Validates identities and parses unique CSVs before starting listeners and peer supervisors.
    /// </summary>
    /// <param name="path">Absolute config path; relative inputs and outputs resolve beside it.</param>
    /// <param name="commands">Enable JSON Lines command dispatch.</param>
    /// <param name="outputOverride">Optional receive dump for a single peer, relative to the working directory.</param>
    /// <param name="stop">Host shutdown signal.</param>
    /// <param name="logger">Shared CLI diagnostic sink, independent of stdout and route dumps.</param>
    private static async Task RunAsync(string path, bool commands, string? outputOverride, CancellationTokenSource stop,
        ILogger<BgpPeerSessionManager> logger)
    {
        var peers = await PeerConfig.LoadAsync(path, stop.Token);
        if (outputOverride is not null)
        {
            if (peers.Length != 1 || peers[0].Output is not null)
            {
                throw new InvalidDataException("--output requires one peer with no output path already configured.");
            }
            peers[0] = peers[0] with { Output = Path.GetFullPath(outputOverride) };
        }
        string directory = Path.GetDirectoryName(path)!;
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var datasets = new Dictionary<string, IReadOnlyList<(BgpRoute Route, (IPNetwork Prefix, IPAddress NextHop)? Mp)>>(comparer);
        var names = new HashSet<string>(StringComparer.Ordinal);
        var outputs = new HashSet<string>(comparer);
        var endpoints = new HashSet<(IPEndPoint, IPAddress)>();
        var entries = peers.Select(config =>
        {
            var (local, peer, open) = config.Resolve();
            if (string.IsNullOrWhiteSpace(config.Name) || !names.Add(config.Name) || string.IsNullOrWhiteSpace(config.Routes))
            {
                throw new InvalidDataException("Each peer requires a unique nonempty name and a routes path.");
            }
            if (!endpoints.Add((local, peer.Address)))
            {
                throw new InvalidDataException($"Ambiguous inbound peer {peer.Address} on {local}.");
            }
            var routes = Path.GetFullPath(config.Routes, directory);
            var output = config.Output is null ? null : Path.GetFullPath(config.Output, directory);
            if (output is not null && !outputs.Add(output))
            {
                throw new InvalidDataException($"Multiple peers use output file '{output}'.");
            }
            return (config, local, peer, open, routes, output);
        }).ToArray();
        foreach (var routes in entries.Select(p => p.routes).Distinct(comparer))
        {
            var rows = await BgpRouteCsvReader.ReadAnnouncementsAsync(routes, stop.Token).ToArrayAsync(stop.Token);
            datasets.Add(routes, Array.AsReadOnly(rows));
            if (logger.IsEnabled(LogLevel.Information))
            {
                BgpLog.RoutesLoaded(logger, rows.Length, Path.GetRelativePath(directory, routes));
            }
        }

        var live = commands ? new BgpLiveCommands(Console.Out) : null;
        var workers = new List<Task>();
        var resources = new Stack<IDisposable>();
        var fatal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            foreach (var group in entries.GroupBy(p => p.local))
            {
                var listener = new BgpTcpListener(group.Key);
                resources.Push(listener);
                BgpLog.ListenerStarted(logger, listener.LocalEndPoint);
                var inboxes = new Dictionary<IPAddress, Channel<Socket>>();
                foreach (var (config, _, peer, open, routes, output) in group)
                {
                    var source = new BgpRouteFileSource(routes, config.LocalAs == config.PeerAs) { Snapshot = datasets[routes] };
                    var manager = new BgpPeerSessionManager(logger)
                    {
                        Passive = config.Passive,
                        SessionUpdates = source.ReadUpdatesAsync,
                        EndOfRib = config.EndOfRib,
                        LiveCommands = live,
                        PeerName = config.Name,
                    };
                    if (output is not null)
                    {
                        var dump = new StreamWriter(new FileStream(output, FileMode.CreateNew, FileAccess.Write, FileShare.Read));
                        resources.Push(dump);
                        bool includeId = BgpAddPath.Offers(open).Receive != BgpAddPathFamilies.None;
                        dump.WriteLine(BgpReceivedRouteCsv.Header + (includeId ? ",path_id" : "") + ",local_pref,communities");
                        dump.Flush();
                        manager.DecodedUpdateReceived += update =>
                        {
                            try
                            {
                                BgpReceivedRouteCsv.Write(dump, peer.Address, update, includeId);
                            }
                            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                            {
                                fatal.TrySetException(new IOException($"Incomplete dump to '{output}'.", ex));
                                throw;
                            }
                        };
                    }
                    var inbox = Channel.CreateBounded<Socket>(1);
                    inboxes.Add(peer.Address, inbox);
                    workers.Add(manager.RunPeerAsync(listener.LocalEndPoint, inbox.Reader.ReadAsync, peer, open, config.PeerAs, stop.Token));

                }
                workers.Add(DispatchAsync(listener, inboxes, stop.Token));
            }
            if (live is not null)
            {
                // EOF stops command input, not peer sessions. A terminal read may block on Windows.
                _ = Task.Run(async () =>
                {
                    try
                    {
                        using var stdin = new StreamReader(Console.OpenStandardInput());
                        await live.ReadAsync(stdin, stop.Token);
                    }
                    catch (IOException ex)
                    {
                        fatal.TrySetException(ex);
                    }
                });
            }
            var finished = await Task.WhenAny(workers.Append(fatal.Task));
            await finished;
        }
        finally
        {
            await stop.CancelAsync();
            try
            {
                await Task.WhenAll(workers);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                // Expected on host shutdown or after a startup failure.
            }
            finally
            {
                while (resources.TryPop(out var resource))
                {
                    resource.Dispose();
                }
            }
        }
    }

    /// <summary>
    /// Hands each accepted connection to the configured remote IP for this local listener.
    /// </summary>
    /// <param name="listener">Shared bound endpoint.</param>
    /// <param name="inboxes">Bounded per-peer inbound queues.</param>
    /// <param name="token">Host shutdown.</param>
    private static async Task DispatchAsync(BgpTcpListener listener, Dictionary<IPAddress, Channel<Socket>> inboxes, CancellationToken token)
    {
        try
        {
            while (true)
            {
                var socket = await listener.AcceptAsync(token);
                var address = ((IPEndPoint)socket.RemoteEndPoint!).Address;
                if (!inboxes.TryGetValue(address, out var inbox) || !inbox.Writer.TryWrite(socket))
                {
                    socket.Dispose();
                }
            }
        }
        finally
        {
            foreach (var inbox in inboxes.Values)
            {
                while (inbox.Reader.TryRead(out var socket))
                {
                    socket.Dispose();
                }
            }
        }
    }
}
