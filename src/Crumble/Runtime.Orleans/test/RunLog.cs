using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace _42.Crumble.Runtime.Orleans.UnitTests;

/// <summary>Keeps the errors and the warnings that are logged.</summary>
internal sealed class RunLog : ILoggerProvider, ILogger
{
    private readonly ConcurrentQueue<(LogLevel Level, string Message, Exception? Exception)> _entries = new();

    public IReadOnlyList<(string Message, Exception? Exception)> Errors =>
        [.. _entries.Where(static entry => entry.Level >= LogLevel.Error).Select(static entry => (entry.Message, entry.Exception))];

    public IEnumerable<Exception?> Exceptions => Errors.Select(static error => error.Exception);

    /// <summary>Waits for the warning with <paramref name="exception"/> and returns its message.</summary>
    public async Task<string> WarningWithAsync(Exception exception)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        while (true)
        {
            var found = _entries.FirstOrDefault(entry => entry.Level == LogLevel.Warning && entry.Exception == exception);

            if (found.Message is not null)
            {
                return found.Message;
            }

            await Task.Delay(10, timeout.Token);
        }
    }

    public ILogger CreateLogger(string categoryName) => this;

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        if (IsEnabled(logLevel))
        {
            _entries.Enqueue((logLevel, formatter(state, exception), exception));
        }
    }

    public void Dispose()
    {
        // no operation
    }
}
