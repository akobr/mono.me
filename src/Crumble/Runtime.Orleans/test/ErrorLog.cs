using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace _42.Crumble.Runtime.Orleans.UnitTests;

/// <summary>Keeps the errors that are logged.</summary>
internal sealed class ErrorLog : ILoggerProvider, ILogger
{
    private readonly ConcurrentQueue<(string Message, Exception? Exception)> _errors = new();

    public IReadOnlyList<(string Message, Exception? Exception)> Errors => [.. _errors];

    public IEnumerable<Exception?> Exceptions => Errors.Select(static error => error.Exception);

    public ILogger CreateLogger(string categoryName) => this;

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Error;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        if (IsEnabled(logLevel))
        {
            _errors.Enqueue((formatter(state, exception), exception));
        }
    }

    public void Dispose()
    {
        // no operation
    }
}
