using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace _42.Crumble.Testing;

/// <summary>Keeps the messages that a class logs, each as "level: message". The tests of the events link this file.</summary>
internal sealed class LogRecorder<T> : ILogger<T>
{
    private readonly ConcurrentQueue<string> _entries = new();

    public IEnumerable<string> Entries => _entries;

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        _entries.Enqueue($"{logLevel}: {formatter(state, exception)}");
    }

    public void Clear() => _entries.Clear();
}
