using Newtonsoft.Json.Linq;

namespace _42.Platform.Exhibition.Director.UnitTests.Support;

// A write as the fake API received it. Route is the kind of the call: configuration, annotations or key-values. At is
// the time on the clock of the test.
internal sealed record FakeWrite(
    int Number,
    string Method,
    string Path,
    string View,
    string Route,
    string Key,
    string? ContentType,
    JToken? Body,
    string? Authorization,
    DateTimeOffset At)
{
    public const string ConfigurationRoute = "configuration";
    public const string AnnotationRoute = "annotations";
    public const string KeyValueRoute = "key-values";

    // The body as one line of text, for a test that looks for a value in it.
    public string BodyText => Body?.ToString(Newtonsoft.Json.Formatting.None) ?? string.Empty;

    public bool Writes(string key, string text)
    {
        return string.Equals(Key, key, StringComparison.Ordinal) && BodyText.Contains(text, StringComparison.Ordinal);
    }
}
