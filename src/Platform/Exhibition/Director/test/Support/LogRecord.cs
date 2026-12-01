using Microsoft.Extensions.Logging;

namespace _42.Platform.Exhibition.Director.UnitTests.Support;

internal sealed record LogRecord(string Category, LogLevel Level, string Message, Exception? Exception);
