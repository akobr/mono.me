using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace _42.Crumble.Testing;

/// <summary>Keeps the messages that a scheduler logs, each as "level: message". The tests of the scheduler on Orleans link this file.</summary>
/// <typeparam name="TCategory">The class that logs.</typeparam>
internal sealed class LogRecorder<TCategory> : ILogger<TCategory>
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
}
