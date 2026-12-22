using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace _42.Crumble.Runtime.Orleans.IntegrationTests;

/// <summary>Keeps the errors that the silos log.</summary>
public sealed class SiloLog : ILoggerProvider, ILogger
{
    private static readonly ConcurrentQueue<(string Message, Exception? Exception)> Errors = new();

    /// <summary>Waits for an error whose message contains <paramref name="text"/>.</summary>
    public static async Task<(string Message, Exception? Exception)> ErrorWith(string text)
    {
        using var timeout = new CancellationTokenSource(Rendezvous.Timeout);

        while (true)
        {
            var found = Errors.FirstOrDefault(error => error.Message.Contains(text, StringComparison.Ordinal));

            if (found.Message is not null)
            {
                return found;
            }

            await Task.Delay(10, timeout.Token);
        }
    }

    public ILogger CreateLogger(string categoryName) => this;

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Error;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        if (IsEnabled(logLevel))
        {
            Errors.Enqueue((formatter(state, exception), exception));
        }
    }

    public void Dispose()
    {
        // no operation: the errors are read after a silo has stopped too
    }
}
