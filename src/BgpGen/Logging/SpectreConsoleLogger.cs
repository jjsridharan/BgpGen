using Microsoft.Extensions.Logging;
using Spectre.Console;

namespace BgpGen.Logging;

/// <summary>
/// Writes one diagnostic at a time to stderr. Never writes to the live-command stream.
/// </summary>
internal sealed class SpectreConsoleLogger : ILogger<BgpPeerSessionManager>
{
    /// <summary>
    /// Minimum enabled severity.
    /// </summary>
    private readonly LogLevel minimum;

    /// <summary>
    /// Interactive renderer; redirected diagnostics use plain, unwrapped lines.
    /// </summary>
    private readonly IAnsiConsole? console;

    /// <summary>
    /// Creates a CLI logger shared by all configured peers.
    /// </summary>
    /// <param name="minimum">Lowest severity to print.</param>
    internal SpectreConsoleLogger(LogLevel minimum)
    {
        this.minimum = minimum;
        if (!Console.IsErrorRedirected && Environment.GetEnvironmentVariable("NO_COLOR") is null)
        {
            console = AnsiConsole.Create(new AnsiConsoleSettings
            {
                Out = new AnsiConsoleOutput(Console.Error),
            });
        }
    }

    /// <inheritdoc/>
    public bool IsEnabled(LogLevel logLevel)
    {
        return logLevel >= minimum && logLevel != LogLevel.None;
    }

    /// <inheritdoc/>
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull
    {
        return null;
    }

    /// <inheritdoc/>
    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        if (!IsEnabled(logLevel))
        {
            return;
        }

        var (level, color) = logLevel switch
        {
            LogLevel.Error or LogLevel.Critical => ("ERROR", "red"),
            LogLevel.Warning => ("WARN", "yellow"),
            LogLevel.Information => ("INFO", "green"),
            _ => ("DEBUG", "cyan"),
        };
        string message = formatter(state, exception).ReplaceLineEndings(" ").Replace("\u001b", "");
        var now = TimeProvider.System.GetUtcNow();
        if (console is null)
        {
            Console.Error.WriteLine($"{now:O} {level} [{eventId.Id}] {message}");
            return;
        }

        var label = eventId.Name switch
        {
            nameof(BgpLog.RoutesLoaded) => "LOAD",
            nameof(BgpLog.ListenerStarted) => "LISTEN",
            nameof(BgpLog.SessionEstablished) => "UP",
            nameof(BgpLog.SessionEnded) => "DOWN",
            nameof(BgpLog.Notification) => "NOTIFY",
            nameof(BgpLog.EndOfRib) => "EOR",
            nameof(BgpLog.ReplayCompleted) => "TX",
            nameof(BgpLog.Retry) => "RETRY",
            _ => level,
        };
        console.MarkupLine($"[dim]{now:HH:mm:ss.fff}Z[/] [bold {color}]{label,-6}[/] {Markup.Escape(message)}");
    }
}
