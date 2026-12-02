using System.IO.Abstractions;
using System.IO.Compression;
using System.Text.Json;

namespace _42.Testing.UI.Automation.Runtime.Recording;

// Reads the calls of a Playwright trace.zip: the JSON lines of its *.trace entries (not *.network or *.stacks), pairing
// each before event with its after event. Lines of other types (snapshots, screencast frames, logs) are skipped, as is a
// line that is not JSON (a trace cut short).
public static class TraceReader
{
    public static async Task<TraceLog> ReadAsync(IFileSystem fileSystem, string path, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        await using var stream = fileSystem.File.OpenRead(path);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
        var lines = new List<string>();
        foreach (var entry in archive.Entries.Where(entry => entry.FullName.EndsWith(".trace", StringComparison.Ordinal)).OrderBy(entry => entry.FullName, StringComparer.Ordinal))
        {
            await using var content = entry.Open();
            using var reader = new StreamReader(content);
            while (await reader.ReadLineAsync(cancellationToken) is { } line)
            {
                lines.Add(line);
            }
        }

        return Parse(lines);
    }

    public static TraceLog Parse(IEnumerable<string> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);

        var befores = new List<JsonElement>();
        var afters = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        double? wallTime = null;
        double? monotonicTime = null;

        foreach (var line in lines)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            JsonElement root;
            try
            {
                using var document = JsonDocument.Parse(line);
                root = document.RootElement.Clone();
            }
            catch (JsonException)
            {
                continue;
            }

            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("type", out var type))
            {
                continue;
            }

            switch (type.GetString())
            {
                case "context-options":
                    wallTime ??= Number(root, "wallTime");
                    monotonicTime ??= Number(root, "monotonicTime");
                    break;
                case "before" when Text(root, "callId") is not null:
                    befores.Add(root);
                    break;
                case "after" when Text(root, "callId") is { } id:
                    afters[id] = root;
                    break;
            }
        }

        var calls = befores
            .Select(before =>
            {
                var id = Text(before, "callId")!;
                var after = afters.GetValueOrDefault(id);
                var ended = after.ValueKind == JsonValueKind.Object;
                return new TraceCall(
                    id,
                    Text(before, "parentId"),
                    Text(before, "class") ?? string.Empty,
                    Text(before, "method") ?? string.Empty,
                    Text(before, "title") ?? Text(before, "apiName"),
                    before.TryGetProperty("params", out var parameters) ? parameters : default,
                    Number(before, "startTime") ?? 0,
                    ended ? Number(after, "endTime") : null,
                    ended ? Error(after) : null);
            })
            .OrderBy(call => call.StartTime)
            .ToList();

        return new TraceLog(calls, wallTime, monotonicTime);
    }

    private static string? Error(JsonElement after)
    {
        if (!after.TryGetProperty("error", out var error) || error.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            return null;
        }

        // { "message": … } in newer traces, { "error": { "message": … } } in older ones.
        if (error.ValueKind == JsonValueKind.Object)
        {
            if (Text(error, "message") is { } message)
            {
                return message;
            }

            if (error.TryGetProperty("error", out var inner) && inner.ValueKind == JsonValueKind.Object && Text(inner, "message") is { } innerMessage)
            {
                return innerMessage;
            }
        }

        return error.ValueKind == JsonValueKind.String ? error.GetString() : "failed";
    }

    private static string? Text(JsonElement element, string name)
    {
        return element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    }

    private static double? Number(JsonElement element, string name)
    {
        return element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetDouble() : null;
    }
}
