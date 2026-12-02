using Microsoft.Extensions.Logging;

namespace _42.Platform.Exhibition.Shared.UnitTests.Support;

internal sealed record LogRecord(string Category, LogLevel Level, string Message, Exception? Exception);
