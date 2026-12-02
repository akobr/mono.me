using System.IO.Abstractions.TestingHelpers;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace _42.Testing.UI.Automation.Runtime.UnitTests.Fakes;

// The JSON lines of a Playwright trace (trace.trace) in the shapes Playwright 1.63 writes them, built call by call:
// before and after events with callId, parentId, class, method, title, params and the monotonic times.
internal sealed class TraceFixture
{
    private readonly List<string> lines = [];
    private int nextCall = 1;

    public TraceFixture(double wallTime = 1796246425546, double monotonicTime = 978.7)
    {
        lines.Add(Line(new JsonObject { ["type"] = "context-options", ["version"] = 8, ["wallTime"] = wallTime, ["monotonicTime"] = monotonicTime }));
    }

    public IReadOnlyList<string> Lines => lines;

    // A call that started at start and ended at end (null: it did not end); returns its callId.
    public string Call(string @class, string method, double start, double? end, object? parameters = null, string? title = null, string? parentId = null, string? error = null)
    {
        var id = $"call@{nextCall++}";
        var before = new JsonObject
        {
            ["type"] = "before",
            ["callId"] = id,
            ["startTime"] = start,
            ["class"] = @class,
            ["method"] = method,
            ["params"] = parameters is null ? new JsonObject() : JsonSerializer.SerializeToNode(parameters),
            ["stepId"] = $"pw:api@{nextCall}",
        };

        if (title is not null)
        {
            before["title"] = title;
        }

        if (parentId is not null)
        {
            before["parentId"] = parentId;
        }

        lines.Add(Line(before));
        if (end is { } ended)
        {
            var after = new JsonObject { ["type"] = "after", ["callId"] = id, ["endTime"] = ended };
            if (error is not null)
            {
                after["error"] = new JsonObject { ["message"] = error, ["stack"] = "ExpectError: …" };
            }

            lines.Add(Line(after));
        }

        return id;
    }

    // A tracing group that ends later: EndGroup writes its after event.
    public string Group(string title, double start, string? parentId = null)
    {
        var id = $"call@{nextCall++}";
        var before = new JsonObject { ["type"] = "before", ["callId"] = id, ["startTime"] = start, ["class"] = "Tracing", ["method"] = "tracingGroup", ["params"] = new JsonObject(), ["title"] = title };
        if (parentId is not null)
        {
            before["parentId"] = parentId;
        }

        lines.Add(Line(before));
        return id;
    }

    public void EndGroup(string id, double end)
    {
        lines.Add(Line(new JsonObject { ["type"] = "after", ["callId"] = id, ["endTime"] = end }));
    }

    public string Expect(string selector, string expression, double start, double end, string? parentId = null, string? expected = null, bool isNot = false, bool substring = false, string? error = null, string title = "Expect \"ToBeVisibleAsync\"")
    {
        var parameters = new Dictionary<string, object?>
        {
            ["selector"] = selector,
            ["expression"] = expression,
            ["expectedNumber"] = 0,
            ["isNot"] = isNot,
            ["timeout"] = 5000,
        };

        if (expected is not null)
        {
            parameters["expectedText"] = new[] { new Dictionary<string, object> { ["string"] = expected, ["matchSubstring"] = substring, ["normalizeWhiteSpace"] = true } };
        }

        return Call("Frame", "expect", start, end, parameters, title, parentId, error);
    }

    // trace.zip with this trace, as Tracing.StopAsync writes it, into the file system.
    public void WriteZip(MockFileSystem fileSystem, string path)
    {
        using var memory = new MemoryStream();
        using (var archive = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
        {
            Add(archive, "trace.trace", string.Join('\n', lines) + "\n");
            Add(archive, "trace.network", "{\"type\":\"resource-snapshot\"}\n");
            Add(archive, "trace.stacks", "{}");
        }

        fileSystem.AddFile(path, new MockFileData(memory.ToArray()));
    }

    private static void Add(ZipArchive archive, string name, string content)
    {
        var entry = archive.CreateEntry(name);
        using var stream = entry.Open();
        var bytes = Encoding.UTF8.GetBytes(content);
        stream.Write(bytes, 0, bytes.Length);
    }

    private static string Line(JsonObject value)
    {
        return value.ToJsonString();
    }
}
