namespace _42.Platform.UI.Admin.AutomationTests.Tests.KeyValues;

// A key of the values store and its value, in the model of a test.
public sealed record KeyValueEntry(string Key, string Value)
{
    // The pair that Import makes of an .env line, the other way round of PlatformData.ToEnvKey: "__" is '.' and the key is
    // in lower case (DB__PASSWORD=x is db.password with x).
    public static KeyValueEntry FromEnvLine(string line)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(line);

        var separator = line.IndexOf('=', StringComparison.Ordinal);
        var key = line[..separator].Replace("__", ".", StringComparison.Ordinal).ToLowerInvariant();
        return new KeyValueEntry(key, line[(separator + 1)..]);
    }
}
