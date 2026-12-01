using System;
using Microsoft.Extensions.Logging;

namespace _42.Platform.Exhibition.Apps.Shared.UnitTests.Support;

// One line of the log of a service under test. Text is everything of it that a reader of the log would see: the
// message and the exception with its inner ones.
internal sealed record RecordedLog(string Category, LogLevel Level, string Message, Exception? Exception)
{
    public string Text => Exception is null ? Message : $"{Message}\n{Exception}";
}
