using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Extensions.Logging;

namespace _42.Platform.Exhibition.Apps.Shared.UnitTests.Support;

// The only logger of a service under test: it keeps the lines instead of writing them, so a test can tell what went to
// the log, and the console of a test run stays for the test results.
internal sealed class RecordedLogs : ILoggerProvider
{
    private readonly ConcurrentQueue<RecordedLog> _lines = new();

    public IReadOnlyList<RecordedLog> Lines => [.. _lines];

    // The lines of a level or above, of every category that starts with the prefix.
    public IReadOnlyList<RecordedLog> Of(LogLevel level, string categoryPrefix = "")
    {
        return [.. _lines.Where(line => line.Level >= level && line.Category.StartsWith(categoryPrefix, StringComparison.Ordinal))];
    }

    public ILogger CreateLogger(string categoryName)
    {
        return new Logger(categoryName, _lines);
    }

    public void Dispose()
    {
    }

    private sealed class Logger : ILogger
    {
        private readonly string _category;
        private readonly ConcurrentQueue<RecordedLog> _lines;

        public Logger(string category, ConcurrentQueue<RecordedLog> lines)
        {
            _category = category;
            _lines = lines;
        }

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
        {
            return null;
        }

        public bool IsEnabled(LogLevel logLevel)
        {
            return logLevel != LogLevel.None;
        }

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            _lines.Enqueue(new RecordedLog(_category, logLevel, formatter(state, exception), exception));
        }
    }
}
