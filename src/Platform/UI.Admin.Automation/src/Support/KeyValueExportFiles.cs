using System.Text.Json.Nodes;

namespace _42.Platform.UI.Admin.Automation.Support;

// Checks of the files the values store's Export downloads (DownloadedFile): the key/value document
// ({"Format":"2s.key-values.v1","Items":[{"Key","Protection","Value"?,"ContentType"?}]}, a secret without "Value"
// unless the secret values were included), the flat JSON object (key → value, secrets without a value left out) and
// the .env lines (KEY__PART=value, a key's '.' as "__" in upper case). Each check throws with what is wrong about the
// test's own key, never with a value, which may be a secret, or with the file's text, which may hold other keys of the
// view.
public static class KeyValueExportFiles
{
    public const string DocumentFormat = "2s.key-values.v1";

    // The items of a key/value document, after a check of its format.
    public static IReadOnlyList<JsonObject> DocumentItems(DownloadedFile file)
    {
        ArgumentNullException.ThrowIfNull(file);

        var document = JsonNode.Parse(file.Text)?.AsObject()
            ?? throw new InvalidOperationException($"{file.SuggestedFilename} is no JSON object.");
        var format = document["Format"]?.GetValue<string>();
        if (format != DocumentFormat)
        {
            throw new InvalidOperationException($"{file.SuggestedFilename} has the format '{format}', not '{DocumentFormat}'.");
        }

        var items = document["Items"]?.AsArray() ?? throw new InvalidOperationException($"{file.SuggestedFilename} has no Items.");
        return items.OfType<JsonObject>().ToList();
    }

    // The item of the key has the level and the value (null: the item has no value).
    public static void ExpectItem(IReadOnlyList<JsonObject> items, string key, string protection, string? value)
    {
        ArgumentNullException.ThrowIfNull(items);

        var item = items.SingleOrDefault(candidate => string.Equals(candidate["Key"]?.GetValue<string>(), key, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException($"The key/value document has no item '{key}'.");
        var actualProtection = item["Protection"]?.GetValue<string>();
        var actualValue = item["Value"]?.GetValue<string>();
        if (actualProtection != protection)
        {
            throw new InvalidOperationException($"The item '{key}' of the key/value document is {actualProtection}, not {protection}.");
        }

        if (actualValue != value)
        {
            throw new InvalidOperationException($"The item '{key}' of the key/value document has {Difference(actualValue, value)}.");
        }
    }

    // No item of a secret level carries a value.
    public static void ExpectNoSecretValues(IReadOnlyList<JsonObject> items)
    {
        ArgumentNullException.ThrowIfNull(items);

        var withValues = items
            .Where(item => item["Protection"]?.GetValue<string>() is { } protection && protection != "Public" && item["Value"] is not null)
            .Select(item => item["Key"]?.GetValue<string>())
            .ToList();
        if (withValues.Count > 0)
        {
            throw new InvalidOperationException($"The key/value document carries the values of the secrets {string.Join(", ", withValues)}.");
        }
    }

    public static JsonObject FlatValues(DownloadedFile file)
    {
        ArgumentNullException.ThrowIfNull(file);
        return JsonNode.Parse(file.Text)?.AsObject() ?? throw new InvalidOperationException($"{file.SuggestedFilename} is no JSON object.");
    }

    // The flat JSON has the value for the key (null: the key is not in it, not even without a value).
    public static void ExpectFlatValue(JsonObject values, string key, string? value)
    {
        ArgumentNullException.ThrowIfNull(values);

        var exists = values.TryGetPropertyValue(key, out var node);
        if (value is null)
        {
            if (exists)
            {
                throw new InvalidOperationException($"The flat JSON has the key '{key}', which it should leave out.");
            }

            return;
        }

        if (!exists)
        {
            throw new InvalidOperationException($"The flat JSON has no key '{key}'.");
        }

        var actual = node?.GetValue<string>();
        if (actual != value)
        {
            throw new InvalidOperationException($"The flat JSON has {Difference(actual, value)} for '{key}'.");
        }
    }

    // The .env file has the line <envKey>=<value> (envKey: the key in its .env form).
    public static void ExpectEnvLine(DownloadedFile file, string envKey, string value)
    {
        var lines = EnvLines(file);
        if (lines.Contains($"{envKey}={value}", StringComparer.Ordinal))
        {
            return;
        }

        var what = lines.Any(line => IsLineOf(line, envKey)) ? "another value in the line" : "no line";
        throw new InvalidOperationException($"{file.SuggestedFilename} has {what} of {envKey}.");
    }

    // The .env file has no line of the key (its .env form).
    public static void ExpectNoEnvLine(DownloadedFile file, string envKey)
    {
        if (EnvLines(file).Any(line => IsLineOf(line, envKey)))
        {
            throw new InvalidOperationException($"{file.SuggestedFilename} has a line of {envKey}, which it should leave out.");
        }
    }

    // The file does not carry the text anywhere (a secret value).
    public static void ExpectAbsent(DownloadedFile file, string text)
    {
        ArgumentNullException.ThrowIfNull(file);

        if (file.Text.Contains(text, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"{file.SuggestedFilename} carries a secret value, which it should leave out.");
        }
    }

    private static string[] EnvLines(DownloadedFile file)
    {
        ArgumentNullException.ThrowIfNull(file);
        return file.Text.Split('\n').Select(line => line.TrimEnd('\r')).ToArray();
    }

    private static bool IsLineOf(string line, string envKey)
    {
        return line.StartsWith($"{envKey}=", StringComparison.Ordinal);
    }

    // How a value differs from the expected one, without either.
    private static string Difference(string? actual, string? expected)
    {
        return actual is null ? "no value" : expected is null ? "a value, which it should leave out" : "another value";
    }
}
