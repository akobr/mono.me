using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace _42.Crumble.Actions.Message.AzureStorageQueue.Orleans.UnitTests;

internal sealed class RecordingLogger<T> : ILogger<T>
{
    /// <summary>Gets what was logged. The messages of one poll can end at the same moment.</summary>
    public ConcurrentQueue<(LogLevel Level, string Text)> Entries { get; } = [];

    public IEnumerable<string> Warnings => Entries.Where(static entry => entry.Level == LogLevel.Warning).Select(static entry => entry.Text);

    public IEnumerable<string> Errors => Entries.Where(static entry => entry.Level == LogLevel.Error).Select(static entry => entry.Text);

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
        Entries.Enqueue((logLevel, formatter(state, exception)));
}
