using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;

namespace BgpGen.Tests;

/// <summary>
/// Runs the actual CLI with a temporary config and an independently scripted loopback peer.
/// </summary>
public sealed partial class CliTests
{
    /// <summary>
    /// Help and version requests work without configuration and stay plain when piped.
    /// </summary>
    /// <param name="arguments">The information request.</param>
    /// <param name="expected">A representative detail from the requested topic.</param>
    [Theory]
    [InlineData("--help", "--config <FILE>")]
    [InlineData("-h", "dotnet BgpGen.dll --help examples")]
    [InlineData("help config", "\"peerAs\": 64513")]
    [InlineData("--help routes", "prefix,next_hop,as_path,origin")]
    [InlineData("--help commands", "\"asPath\":[64512]")]
    [InlineData("--help capabilities", "\"ipv6-unicast\"")]
    [InlineData("-h examples", "dotnet BgpGen.dll --config docs/examples/receiver/peers.json --output received.csv")]
    [InlineData("--version", "BgpGen ")]
    public async Task OfflineHelpIsPipeFriendly(string arguments, string expected)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var process = StartCore(arguments.Split(' '), emulateActions: true);
        var output = await process.StandardOutput.ReadToEndAsync(limit.Token);
        var error = await process.StandardError.ReadToEndAsync(limit.Token);
        await process.WaitForExitAsync(limit.Token);
        Assert.Equal(0, process.ExitCode);
        Assert.Empty(error);
        Assert.DoesNotContain('\u001b', output);
        Assert.Contains(expected, output);
        if (arguments == "--help commands")
        {
            var lines = output.Split('\n').Where(line => line.StartsWith('{')).ToArray();
            Assert.Equal(3, lines.Length);
            foreach (var line in lines)
            {
                using var message = JsonDocument.Parse(line);
                Assert.True(message.RootElement.TryGetProperty("session", out _));
            }
        }
    }

    /// <summary>
    /// Invalid options must not start a session or insert usage text into the command channel.
    /// </summary>
    /// <param name="arguments">Malformed invocation.</param>
    [Theory]
    [InlineData("")]
    [InlineData("--help unknown")]
    [InlineData("--unknown")]
    [InlineData("--commands")]
    [InlineData("--config --commands")]
    [InlineData("--config first.json --config second.json")]
    [InlineData("--config=first.json --config second.json")]
    [InlineData("--config peers.json --commands false")]
    [InlineData("--commands --help")]
    [InlineData("--config peers.json --commands --commands")]
    [InlineData("--config peers.json --output")]
    [InlineData("--config peers.json --verbose --log-level debug")]
    [InlineData("--config peers.json --log-level")]
    [InlineData("--config peers.json --log-level verbose")]
    [InlineData("--config peers.json --log-level 0")]
    public async Task UsageErrorsGoToStandardError(string arguments)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var process = Start(arguments.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        await process.WaitForExitAsync(limit.Token);
        Assert.Equal(2, process.ExitCode);
        Assert.Empty(await process.StandardOutput.ReadToEndAsync(limit.Token));
        Assert.NotEmpty(await process.StandardError.ReadToEndAsync(limit.Token));
    }

    /// <summary>
    /// Disabling operational diagnostics must not turn a startup failure into a silent exit.
    /// </summary>
    [Fact]
    public async Task SilentModeStillReportsMissingConfiguration()
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var missing = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.json");
        using var process = Start("--config", missing, "--log-level", "none");
        await process.WaitForExitAsync(limit.Token);
        Assert.Equal(1, process.ExitCode);
        Assert.Contains(Path.GetFileName(missing), await process.StandardError.ReadToEndAsync(limit.Token));
        Assert.Empty(await process.StandardOutput.ReadToEndAsync(limit.Token));
    }

    /// <summary>
    /// Reads the OS-assigned endpoint from the plain stderr listener diagnostic.
    /// </summary>
    /// <param name="process">Running CLI with redirected diagnostics.</param>
    /// <param name="token">Test deadline.</param>
    /// <returns>The listener endpoint.</returns>
    private static async Task<IPEndPoint> ReadListenerAsync(Process process, CancellationToken token)
    {
        const string marker = "Listening on ";
        while (await process.StandardError.ReadLineAsync(token) is string line)
        {
            Assert.DoesNotContain('\u001b', line);
            int start = line.IndexOf(marker, StringComparison.Ordinal);
            if (start >= 0)
            {
                return IPEndPoint.Parse(line[(start + marker.Length)..]);
            }
        }

        throw new EndOfStreamException("BgpGen exited before reporting its listener.");
    }

    /// <summary>
    /// Checks native IPv6 and directional extended next-hop permissions on a real CLI connection.
    /// </summary>
    /// <param name="localOffer">Whether the CLI advertises the capability under test.</param>
    /// <param name="remoteOffer">Whether the scripted peer advertises the capability under test.</param>
    /// <param name="extended">Use IPv4 NLRI with an IPv6 next hop instead of native IPv6.</param>
    [Theory]
    [InlineData(true, true, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, true, true)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    public async Task HonorsMpCapabilityDirection(bool localOffer, bool remoteOffer, bool extended)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var token = limit.Token;
        using var peer = new TcpListener(IPAddress.Loopback, 0);
        peer.Start();
        string config = Path.GetTempFileName();
        string routes = Path.GetTempFileName();
        string dump = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.csv");
        try
        {
            string prefix = extended ? "198.51.100.0/24" : "2001:db8:1::/48";
            string[] names = extended ? (localOffer ? ["ipv4-unicast", "extended-next-hop"] : ["ipv4-unicast"])
                : (localOffer ? ["ipv6-unicast"] : []);
            await File.WriteAllTextAsync(config, JsonSerializer.Serialize(new[] { new
            {
                name = "test", routes, output = dump,
                localAddress = "127.0.0.1", peerAddress = "127.0.0.1", listenPort = 0,
                peerPort = ((IPEndPoint)peer.LocalEndpoint).Port, localAs = 64512, peerAs = 64513,
                routerId = "192.0.2.1", capabilities = names,
            } }), token);
            await File.WriteAllTextAsync(routes, $"prefix,next_hop,as_path,origin\n{prefix},2001:db8::1,64512,igp\n203.0.113.0/24,192.0.2.1,64512,igp", token);
            using var process = Start("--config", config);
            try
            {
                using var client = await peer.AcceptTcpClientAsync(token);
                using var stream = client.GetStream();
                byte[] buffer = new byte[4096];
                var open = await BgpMessageReader.ReadAsync(stream, buffer, token);
                var options = Convert.FromHexString(extended ? (localOffer ? "020E0104000100010506000100010002" : "0206010400010001")
                    : (localOffer ? "0206010400020001" : ""));
                Assert.Equal(new BgpMessageHeader((ushort)(29 + options.Length), 1), open);
                Assert.Equal(options, buffer[29..(29 + options.Length)]);

                List<BgpCapability> capabilities = [];
                if (extended || remoteOffer)
                {
                    capabilities.Add(new(1, new byte[] { 0, extended ? (byte)1 : (byte)2, 0, 1 }));
                }
                if (extended && remoteOffer)
                {
                    // The required RFC 8950 tuple need not be first in the capability.
                    capabilities.Add(new(5, Convert.FromHexString("000100020002000100010002")));
                }
                int size = new BgpOpenMessage(64513, 0, 2, capabilities).Write(buffer.AsSpan(19));
                await BgpMessageWriter.WriteAsync(stream, 1, buffer, size, token);
                Assert.Equal(new BgpMessageHeader(19, 4), await BgpMessageReader.ReadAsync(stream, buffer, token));
                await BgpMessageWriter.WriteAsync(stream, 4, buffer, 0, token);

                bool sends = extended ? remoteOffer : localOffer && remoteOffer;
                bool receives = extended ? localOffer : localOffer && remoteOffer;
                byte[] expected = Convert.FromHexString(extended
                    ? "00000027800E190001011020010DB80000000000000000000000010018C63364400101004002040201FC00"
                    : "0000002A800E1C0002011020010DB8000000000000000000000001003020010DB80001400101004002040201FC00");
                if (sends)
                {
                    Assert.Equal(new BgpMessageHeader((ushort)(19 + expected.Length), 2), await BgpMessageReader.ReadAsync(stream, buffer, token));
                    Assert.Equal(expected, buffer[19..(19 + expected.Length)]);
                }
                if (receives)
                {
                    expected.CopyTo(buffer, 19);
                    await BgpMessageWriter.WriteAsync(stream, 2, buffer, expected.Length, token);

                    var withdrawal = new BgpUpdateMessage([], [extended ? BgpIpv6Unicast.EncodeIpv4([IPNetwork.Parse(prefix)])
                        : BgpIpv6Unicast.Encode([IPNetwork.Parse(prefix)])], []);
                    size = withdrawal.Write(buffer.AsSpan(19));
                    Assert.Equal(Convert.FromHexString(extended ? "0000000A800F0700010118C63364" : "0000000D800F0A0002013020010DB80001"), buffer[19..(19 + size)]);
                    await BgpMessageWriter.WriteAsync(stream, 2, buffer, size, token);
                }

                Assert.Equal(new BgpMessageHeader(45, 2), await BgpMessageReader.ReadAsync(stream, buffer, token));
                client.Client.Shutdown(SocketShutdown.Send);
                Assert.Null(await BgpMessageReader.ReadAsync(stream, buffer, token));
                using var csv = new StreamReader(new FileStream(dump, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
                var lines = (await csv.ReadToEndAsync(token)).Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
                Assert.Equal(receives ? 3 : 1, lines.Length);
                if (receives)
                {
                    Assert.StartsWith($"127.0.0.1,announce,{prefix},2001:db8::1,64512,igp,", lines[1]);
                    Assert.Equal($"127.0.0.1,withdraw,{prefix},,,,,,", lines[2]);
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
        finally
        {
            File.Delete(config);
            File.Delete(routes);
            await DeleteDumpAsync(dump);
        }
    }

    /// <summary>
    /// Checks OPEN configuration and CSV delivery, then verifies replay ignores a later edit to the source file.
    /// </summary>
    [Fact]
    public async Task ConfiguredProcessAdvertisesAndReplaysOriginalSnapshot()
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var token = limit.Token;
        using var peer = new TcpListener(IPAddress.Loopback, 0);
        peer.Start();
        string config = Path.GetTempFileName();
        string routes = Path.GetTempFileName();
        string output = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.csv");
        try
        {
            await File.WriteAllTextAsync(config, JsonSerializer.Serialize(new[] { new
            {
                name = "test", routes, output,
                localAddress = "127.0.0.1", peerAddress = "127.0.0.1", listenPort = 0,
                peerPort = ((IPEndPoint)peer.LocalEndpoint).Port, localAs = 64512, peerAs = 64513,
                routerId = "192.0.2.1", holdTimeSeconds = 0, capabilities = new[] { "ipv4-unicast" },
            } }), token);
            const string header = "prefix,next_hop,as_path,origin\n";
            await File.WriteAllTextAsync(routes, header + "203.0.113.0/24,192.0.2.1,64512,igp", token);
            using var process = Start("--config", config);
            try
            {
                byte[] buffer = new byte[4096];
                for (int attempt = 0; attempt < 2; attempt++)
                {
                    using var client = await peer.AcceptTcpClientAsync(token);
                    using var stream = client.GetStream();
                    var open = await BgpMessageReader.ReadAsync(stream, buffer, token);
                    Assert.Equal(new BgpMessageHeader(37, 1), open);
                    Assert.Equal(Convert.FromHexString("04FC000000C0000201080206010400010001"), buffer[19..37]);
                    int size = new BgpOpenMessage(64513, 0, 2, []).Write(buffer.AsSpan(19));
                    await BgpMessageWriter.WriteAsync(stream, 1, buffer, size, token);
                    Assert.Equal(new BgpMessageHeader(19, 4), await BgpMessageReader.ReadAsync(stream, buffer, token));
                    await BgpMessageWriter.WriteAsync(stream, 4, buffer, 0, token);
                    if (attempt == 0)
                    {
                        Assert.Equal(new BgpMessageHeader(45, 2), await BgpMessageReader.ReadAsync(stream, buffer, token));
                        Assert.Equal(Convert.FromHexString("00000012400101004002040201FC00400304C000020118CB0071"), buffer[19..45]);
                        foreach (string hex in new[]
                        {
                            "00000012400101004002040201FC01400304C000020218C6336418CB0071",
                            "00000012400101004002040201FC01400304C000020318C63364",
                            "000418C633640000",
                        })
                        {
                            byte[] payload = Convert.FromHexString(hex);
                            payload.CopyTo(buffer, BgpMessageHeader.Size);
                            await BgpMessageWriter.WriteAsync(stream, 2, buffer, payload.Length, token);
                        }

                        await File.WriteAllTextAsync(routes, header + "bad,192.0.2.1,,igp", token);
                        client.Client.Shutdown(SocketShutdown.Send);
                        Assert.Null(await BgpMessageReader.ReadAsync(stream, buffer, token));
                        using var liveDump = new StreamReader(new FileStream(output, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
                        Assert.Equal(new[]
                        {
                            "peer,action,prefix,next_hop,as_path,origin,attributes_hex,local_pref,communities",
                            "127.0.0.1,announce,198.51.100.0/24,192.0.2.2,64513,igp,40:01:00 40:02:0201FC01 40:03:C0000202,,",
                            "127.0.0.1,announce,203.0.113.0/24,192.0.2.2,64513,igp,40:01:00 40:02:0201FC01 40:03:C0000202,,",
                            "127.0.0.1,announce,198.51.100.0/24,192.0.2.3,64513,igp,40:01:00 40:02:0201FC01 40:03:C0000203,,",
                            "127.0.0.1,withdraw,198.51.100.0/24,,,,,,",
                        }, (await liveDump.ReadToEndAsync(token)).Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries));
                    }
                    else
                    {
                        Assert.Equal(new BgpMessageHeader(45, 2), await BgpMessageReader.ReadAsync(stream, buffer, token));
                        Assert.Equal(Convert.FromHexString("00000012400101004002040201FC00400304C000020118CB0071"), buffer[19..45]);
                    }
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
        finally
        {
            File.Delete(config);
            File.Delete(routes);
            await DeleteDumpAsync(output);
        }
    }

    /// <summary>
    /// Windows can signal process exit before releasing a terminated process's file handles.
    /// Retry sharing violations only, with a bounded cleanup deadline.
    /// </summary>
    /// <param name="path">This test's output file.</param>
    private static async Task DeleteDumpAsync(string path)
    {
        var elapsed = Stopwatch.StartNew();
        while (true)
        {
            try
            {
                File.Delete(path);
                return;
            }
            catch (IOException ex) when (OperatingSystem.IsWindows() && (ex.HResult & 0xffff) == 32 && elapsed.Elapsed < TimeSpan.FromSeconds(3))
            {
                await Task.Delay(20);
            }
        }
    }

    /// <summary>
    /// Starts the compiled app with argument boundaries preserved.
    /// </summary>
    /// <param name="args">CLI switches and values.</param>
    /// <returns>The owned child process.</returns>
    private static Process Start(params string[] args)
    {
        return StartCore(args, emulateActions: false);
    }

    /// <summary>
    /// Starts the CLI with an optional CI profile scoped to the child process.
    /// </summary>
    /// <param name="args">CLI switches and values.</param>
    /// <param name="emulateActions">Exercise Spectre's GitHub Actions terminal detection.</param>
    /// <returns>The owned child process.</returns>
    private static Process StartCore(string[] args, bool emulateActions)
    {
        var info = new ProcessStartInfo("dotnet")
        {
            UseShellExecute = false,
            RedirectStandardError = true,
            RedirectStandardInput = args.Contains("--commands"),
            RedirectStandardOutput = true,
        };
        if (emulateActions)
        {
            info.Environment["GITHUB_ACTIONS"] = "true";
            info.Environment["CI"] = "true";
            info.Environment.Remove("NO_COLOR");
        }
        info.ArgumentList.Add(typeof(BgpHandshake).Assembly.Location);
        foreach (string arg in args)
        {
            info.ArgumentList.Add(arg);
        }

        return Process.Start(info) ?? throw new InvalidOperationException("Could not start BgpGen.");
    }
}
