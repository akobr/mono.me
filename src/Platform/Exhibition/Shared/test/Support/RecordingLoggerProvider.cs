using System.Collections.Concurrent;

using Microsoft.Extensions.Logging;

namespace _42.Platform.Exhibition.Shared.UnitTests.Support;

// Keeps what the service logged, so a test can tell what went to the log from what went to the caller.
internal sealed class RecordingLoggerProvider : ILoggerProvider
{
    private readonly ConcurrentQueue<LogRecord> _records = new();

    public IReadOnlyCollection<LogRecord> Records => _records;

    public ILogger CreateLogger(string categoryName)
    {
        return new RecordingLogger(categoryName, _records);
    }

    public void Dispose()
    {
    }

    private sealed class RecordingLogger(string category, ConcurrentQueue<LogRecord> records) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
        {
            return null;
        }

        public bool IsEnabled(LogLevel logLevel)
        {
            return true;
        }

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            records.Enqueue(new LogRecord(category, logLevel, formatter(state, exception), exception));
        }
    }
}
