using System.Collections.Concurrent;

using Microsoft.Extensions.Logging;

namespace _42.Platform.Exhibition.Director.UnitTests.Support;

// Keeps what the Director logged, so a test can say that a token or a key never reached the log.
internal sealed class RecordingLoggerProvider : ILoggerProvider
{
    private readonly ConcurrentQueue<LogRecord> _records = new();

    public IReadOnlyCollection<LogRecord> Records => _records;

    // Every line with the text of its exception, as a console would print it.
    public string Text => string.Join('\n', _records.Select(record => $"{record.Level} {record.Category}: {record.Message} {record.Exception}"));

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
