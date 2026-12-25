using System.Reflection;
using Spectre.Console;
using Spectre.Console.Cli;
using Spectre.Console.Cli.Help;
using Spectre.Console.Rendering;

namespace BgpGen;

/// <summary>
/// Adds offline BGP guides to Spectre's generated command reference.
/// </summary>
/// <param name="settings">The CLI settings shared with the parser.</param>
internal sealed class CliHelp(ICommandAppSettings settings) : HelpProvider(settings)
{
    /// <summary>
    /// Gets the command to run from the directory containing the application and its examples.
    /// </summary>
    private static string Invocation
    {
        get
        {
            if (string.Equals(Path.GetFileNameWithoutExtension(Environment.ProcessPath), "dotnet", StringComparison.OrdinalIgnoreCase))
            {
                return "dotnet BgpGen.dll";
            }

            return OperatingSystem.IsWindows() ? @".\BgpGen" : "./BgpGen";
        }
    }

    /// <summary>
    /// Gets the build version, including the source revision when supplied by the SDK.
    /// </summary>
    internal static string Version
    {
        get
        {
            var assembly = typeof(Program).Assembly;
            var version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            return $"BgpGen {version ?? assembly.GetName().Version?.ToString()}";
        }
    }

    /// <summary>
    /// Creates a terminal-aware renderer without color escapes in redirected output.
    /// </summary>
    /// <returns>The console used only for CLI help and version output.</returns>
    internal static IAnsiConsole CreateConsole()
    {
        bool plain = Console.IsOutputRedirected || Environment.GetEnvironmentVariable("NO_COLOR") is not null;
        var console = AnsiConsole.Create(new AnsiConsoleSettings
        {
            Ansi = plain ? AnsiSupport.No : AnsiSupport.Detect,
            // CI profile enrichment can otherwise re-enable ANSI for redirected output.
            Enrichment = new ProfileEnrichment { UseDefaultEnrichers = !plain },
        });
        return console;
    }

    /// <inheritdoc/>
    public override IEnumerable<IRenderable> GetHeader(ICommandModel model, ICommandInfo? command)
    {
        yield return new Markup($"[bold deepskyblue1]{Markup.Escape(Version)}[/]\n");
        yield return new Text("A lightweight BGP traffic generator for functional and scale testing.\n\n");
    }

    /// <inheritdoc/>
    public override IEnumerable<IRenderable> GetUsage(ICommandModel model, ICommandInfo? command)
    {
        yield return new Markup($"""
            [bold deepskyblue1]USAGE[/]
              {Invocation} [cyan]--config[/] [yellow]<peers.json>[/] [[[cyan]--commands[/]]] [[[cyan]--output[/] [yellow]<file>[/]]]
                  [[[cyan]--verbose[/] | [cyan]--log-level[/] [yellow]<level>[/]]]
              {Invocation} [cyan]--help[/] [[[yellow]topic[/]]]
              {Invocation} [cyan]--version[/]


            """);
    }

    /// <inheritdoc/>
    public override IEnumerable<IRenderable> GetOptions(ICommandModel model, ICommandInfo? command)
    {
        yield return new Markup("[bold deepskyblue1]OPTIONS[/]\n");
        var options = new Grid().AddColumn().AddColumn();
        var current = command ?? model.DefaultCommand ?? throw new InvalidOperationException("Missing default BgpGen command.");
        foreach (var option in current.Parameters.OfType<ICommandOption>())
        {
            var label = $"  [cyan]--{option.LongNames[0]}[/]";
            if (!option.IsFlag)
            {
                label += $" [yellow]<{option.ValueName}>[/]";
            }

            options.AddRow(label, Markup.Escape(option.Description ?? string.Empty));
        }

        options.AddRow("  [cyan]-h, --help[/]", "Show the overview or a topic.");
        options.AddRow("  [cyan]-v, --version[/]", "Print the build version.");
        yield return options;
    }

    /// <inheritdoc/>
    public override IEnumerable<IRenderable> GetFooter(ICommandModel model, ICommandInfo? command)
    {
        yield return new Markup($"""

            [bold deepskyblue1]FIRST SESSION[/]  Two terminals, no router needed
              [green]{Invocation} --help examples[/]

            [bold deepskyblue1]HELP TOPICS[/]  {Invocation} [cyan]--help[/] [yellow]<topic>[/] or {Invocation} help [yellow]<topic>[/]
              [magenta]config[/]         Peer settings, defaults and paths
              [magenta]routes[/]         Route CSV and receive dumps
              [magenta]commands[/]       Live announcements, withdrawals and replies
              [magenta]capabilities[/]   IPv6, extended next hops, ADD-PATH and End-of-RIB
              [magenta]examples[/]       Connect two peers and verify a withdrawal

            [dim]Guide: https://github.com/jjsridharan/BgpGen/tree/main/docs[/]

            """);
    }

    /// <summary>
    /// Prints a topic before reading configuration or opening any sockets.
    /// </summary>
    /// <param name="console">Destination for human-readable help.</param>
    /// <param name="topic">Requested guide name.</param>
    /// <returns>Zero on success or two for an unknown topic.</returns>
    internal static int PrintTopic(IAnsiConsole console, string topic)
    {
        string? guide = topic switch
        {
            "config" => $$"""
                [bold deepskyblue1]PEER CONFIGURATION[/]
                Use [cyan]--config[/] [yellow]<file>[/] with a nonempty JSON array, even for one peer.
                Keys are case-sensitive. Unknown and duplicate keys are rejected.

                [green][[
                  {
                    "name": "router-a", "routes": "routes.csv",
                    "localAddress": "127.0.0.1", "peerAddress": "127.0.0.1",
                    "localAs": 64512, "peerAs": 64513, "routerId": "192.0.2.1",
                    "listenPort": 1179, "peerPort": 42179
                  }
                ]][/]

                [bold deepskyblue1]REQUIRED[/]
                  [cyan]name[/]                      Unique peer name.
                  [cyan]routes[/]                    CSV file, relative to the configuration file.
                  [cyan]localAddress, peerAddress[/] Local bind and remote IPs of the same family.
                  [cyan]localAs, peerAs[/]           Two-octet AS numbers (1-65535).
                  [cyan]routerId[/]                  Nonzero IPv4-style identifier, even for IPv6.

                [bold deepskyblue1]OPTIONAL[/]
                  [cyan]listenPort, peerPort[/]      Default 179. Use listenPort 0 for a free port.
                  [cyan]passive[/]                   Default false. True disables outbound dialing.
                  [cyan]holdTimeSeconds[/]           Default 90. Use 0 to disable timers or 3-65535.
                  [cyan]output[/]                    New CSV path relative to the configuration file.

                Peers sharing a listener must have distinct remote IPs. For capabilities,
                addPath and endOfRib settings see [green]{{Invocation}} --help capabilities[/].
                """,
            "routes" => $"""
                [bold deepskyblue1]ROUTE CSV[/]
                One announcement per row. A header alone is valid for a receiver.

                [green]prefix,next_hop,as_path,origin
                203.0.113.0/25,192.0.2.1,64512,igp
                203.0.113.128/25,192.0.2.1,64512,igp[/]

                  [cyan]prefix[/]       Network in CIDR notation with host bits clear.
                  [cyan]next_hop[/]     Advertised next hop, not the TCP address.
                  [cyan]as_path[/]      Space-separated AS numbers. No automatic AS prepend.
                  [cyan]origin[/]       igp, egp or incomplete.

                [bold deepskyblue1]OPTIONAL TRAILING COLUMNS[/]
                  [cyan]path_id[/]      Unsigned 32-bit path identifier for ADD-PATH.
                  [cyan]local_pref[/]   iBGP preference (default 100); omitted on eBGP.
                  [cyan]communities[/]  Space-separated standard tags, e.g. 64512:42 64512:43.

                CSVs are loaded once at startup. A reconnect replays the same snapshot.
                For live withdrawals see [green]{Invocation} --help commands[/].

                [bold deepskyblue1]RECEIVE DUMP[/]
                [cyan]--output[/] [yellow]<file>[/] records announcements and withdrawals relative to the
                working directory. Use it only with one peer and no configured output.
                For multiple peers set a distinct output path per peer. Files are never overwritten.
                """,
            "commands" => """
                [bold deepskyblue1]LIVE COMMANDS[/]
                Start with [cyan]--commands[/]. Read JSON Lines on stdout and logs on stderr.
                Wait for the intended peer's [yellow]ready[/] event after initial CSV writes:
                {"event":"ready","peer":"router-a","session":"1"}

                IDs start at 1 per process. Each reconnect gets a new ID. Keep the
                quotes and always use the latest ready event for your peer.

                Replace [yellow]SESSION[/] with the current ID. Send one JSON object per stdin line:
                [green]{"id":"a1","session":"SESSION","op":"announce","prefix":"198.51.100.0/24","nextHop":"192.0.2.1","asPath":[[64512]],"origin":"igp"}
                {"id":"w1","session":"SESSION","op":"withdraw","prefix":"198.51.100.0/24"}[/]

                Include [cyan]pathId[/] on both operations only when ADD-PATH send is negotiated.
                Announcements also accept [cyan]localPref[/] and [cyan]communities[/]. The id correlates
                replies; repeating a command sends it again.

                [bold deepskyblue1]REPLIES[/]
                  [cyan]written[/]           Local write completed. Verify receipt at the peer.
                  [cyan]not_ready[/]         Wait for ready.
                  [cyan]stale_session[/]     Use the new session ID after reconnect.
                  [cyan]delivery_unknown[/]  Check the receiver before deciding whether to retry.

                Check invalid_prefix, family_not_negotiated and path_id_required against
                the peer's negotiated capabilities. Only CSV routes replay on reconnect.
                """,
            "capabilities" => """
                [bold deepskyblue1]BGP CAPABILITIES[/]
                Classic IPv4 unicast needs no optional capabilities. Example peer fields:

                [green]"capabilities": [["ipv6-unicast", "ipv4-unicast", "extended-next-hop"]],
                "addPath": {"ipv4":"send","ipv6":"both"},
                "endOfRib": {"ipv4DelaySeconds":0,"ipv6DelaySeconds":5}[/]

                [cyan]IPv6 unicast[/]
                  Configure ipv6-unicast on both peers. Use an IPv6 prefix and next hop.
                [cyan]IPv4 with an IPv6 next hop[/]
                  Configure ipv4-unicast and extended-next-hop on both peers for
                  bidirectional exchange. TCP transport need not change.
                [cyan]ADD-PATH[/]
                  Set ipv4 and ipv6 independently: none (default), send, receive or both.
                  Sending requires receive support on the other side. IPv6 also needs
                  ipv6-unicast. Use path_id in CSV and pathId in live commands.
                [cyan]End-of-RIB[/]
                  Per-family delays start after initial replay. Zero sends immediately,
                  positive values delay in seconds, omitted or null withholds the marker.
                """,
            "examples" => $$"""
                [bold deepskyblue1]FIRST SESSION[/]  Two terminals on the same machine
                Open both terminals in the BgpGen application directory:
                  [cyan]{{Markup.Escape(AppContext.BaseDirectory)}}[/]

                [bold deepskyblue1]1  START THE RECEIVER[/]  Terminal 1
                  [green]{{Invocation}} --config docs/examples/receiver/peers.json --output received.csv[/]
                  Wait for [cyan]Listening on 127.0.0.1:42179[/]. Pick a new output file each run.

                [bold deepskyblue1]2  START THE SENDER[/]  Terminal 2
                  [green]{{Invocation}} --config docs/examples/peers.json --commands[/]
                  Copy the session ID from [yellow]ready[/] (normally "1" for the first session).

                [bold deepskyblue1]3  WITHDRAW ONE PREFIX[/]  Terminal 2
                  Replace [yellow]SESSION[/] and paste this line into the running sender:
                  [green]{"id":"w1","session":"SESSION","op":"withdraw","prefix":"203.0.113.0/25"}[/]

                [bold deepskyblue1]4  VERIFY RECEIPT[/]  Check the action and prefix columns in received.csv
                  [green]announce[/]  203.0.113.0/25
                  [green]announce[/]  203.0.113.128/25
                  [yellow]withdraw[/]  203.0.113.0/25

                Press Ctrl+C in both terminals. Next: [green]{{Invocation}} --help commands[/]
                """,
            _ => null,
        };

        if (guide is null)
        {
            Console.Error.WriteLine($"Unknown help topic '{topic}'. Choose config, routes, commands, capabilities or examples.");
            return 2;
        }

        // Let terminals soft-wrap long examples instead of inserting newlines into JSON or commands.
        console.Profile.Width = Math.Max(console.Profile.Width, 160);
        console.MarkupLine(guide);
        return 0;
    }
}
