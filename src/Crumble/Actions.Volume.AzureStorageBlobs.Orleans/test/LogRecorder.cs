using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace _42.Crumble.Actions.Volume.AzureStorageBlobs.Orleans.UnitTests;

/// <summary>Keeps the messages that the polling logs, each as "level: message".</summary>
internal sealed class LogRecorder : ILogger<VolumeActionPoolingGrain>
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
