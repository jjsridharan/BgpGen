using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace BgpGen.Tests;

public sealed partial class CliTests
{
    /// <summary>
    /// Checks wire receipt and keeps the command channel independent of the sender's logging level.
    /// </summary>
    /// <param name="logging">Sender verbosity switches.</param>
    [Theory]
    [InlineData("")]
    [InlineData("--verbose")]
    [InlineData("--log-level none")]
    [InlineData("--log-level warning")]
    public async Task QuickStartReceiverRecordsTheAnnouncementsAndWithdrawal(string logging)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var token = limit.Token;
        var examples = Path.Combine(AppContext.BaseDirectory, "docs", "examples");
        var temp = Directory.CreateTempSubdirectory();
        string dump = Path.Combine(temp.FullName, "received.csv");
        var processes = new Stack<Process>();
        try
        {
            // Preserve the examples' peer pairing but let the OS choose unused test ports.
            var rx = LoadExample("receiver");
            var tx = LoadExample("");
            Assert.Equal((int?)rx[0]?["listenPort"], (int?)tx[0]?["peerPort"]);
            rx[0]!["listenPort"] = 0;
            string receiverConfig = Path.Combine(temp.FullName, "receiver.json");
            File.WriteAllText(receiverConfig, rx.ToJsonString());
            var receiver = Start("--config", receiverConfig, "--output", dump);
            processes.Push(receiver);
            tx[0]!["peerPort"] = (await ReadListenerAsync(receiver, token)).Port;
            tx[0]!["listenPort"] = 0;
            string senderConfig = Path.Combine(temp.FullName, "sender.json");
            File.WriteAllText(senderConfig, tx.ToJsonString());
            var sender = Start(["--config", senderConfig, "--commands", .. logging.Split(' ', StringSplitOptions.RemoveEmptyEntries)]);
            processes.Push(sender);
            var ready = JsonSerializer.Deserialize<JsonElement>(await sender.StandardOutput.ReadLineAsync(token) ?? throw new EndOfStreamException());
            Assert.Equal("ready", ready.GetProperty("event").GetString());
            Assert.Equal("1", ready.GetProperty("session").GetString());
            await sender.StandardInput.WriteLineAsync(JsonSerializer.Serialize(new
            {
                id = "w1", session = ready.GetProperty("session").GetString(), op = "withdraw", prefix = "203.0.113.0/25",
            }));
            var reply = JsonSerializer.Deserialize<JsonElement>(await sender.StandardOutput.ReadLineAsync(token) ?? throw new EndOfStreamException());
            Assert.Equal("written", reply.GetProperty("status").GetString());

            string[] rows;
            do
            {
                using var reader = new StreamReader(new FileStream(dump, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
                rows = (await reader.ReadToEndAsync(token)).Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
                if (rows.Length < 4)
                {
                    await Task.Delay(20, token);
                }
            } while (rows.Length < 4);
            Assert.Equal(4, rows.Length);
            Assert.StartsWith("127.0.0.1,announce,203.0.113.0/25,192.0.2.1,64512,igp,", rows[1]);
            Assert.StartsWith("127.0.0.1,announce,203.0.113.128/25,192.0.2.1,64512,igp,", rows[2]);
            Assert.StartsWith("127.0.0.1,withdraw,203.0.113.0/25,", rows[3]);
            sender.Kill();
            await sender.WaitForExitAsync(token);
            var diagnostics = await sender.StandardError.ReadToEndAsync(token);
            Assert.DoesNotContain('\u001b', diagnostics);
            if (logging is "" or "--verbose")
            {
                Assert.Contains(" INFO [200] router-a [1] established", diagnostics);
                Assert.Contains(" INFO [400] router-a [1] initial advertisements: UPDATE frames written=1 ", diagnostics);
                Assert.Equal(logging == "--verbose", diagnostics.Contains(" DEBUG [206] ", StringComparison.Ordinal));
            }
            else
            {
                Assert.Empty(diagnostics);
            }
        }
        finally
        {
            foreach (var process in processes)
            {
                if (!process.HasExited)
                {
                    process.Kill();
                    await process.WaitForExitAsync();
                }
                process.Dispose();
            }
            await DeleteDumpAsync(dump);
            temp.Delete(true);
        }

        JsonArray LoadExample(string subdirectory)
        {
            string folder = Path.Combine(examples, subdirectory);
            var peers = JsonNode.Parse(File.ReadAllText(Path.Combine(folder, "peers.json")))!.AsArray();
            string routes = peers[0]!["routes"]!.GetValue<string>();
            File.Copy(Path.Combine(folder, routes), Path.Combine(temp.FullName, routes));
            return peers;
        }
    }
}
