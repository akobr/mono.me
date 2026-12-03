using System.IO.Abstractions;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace _42.Testing.UI.Automation.Runtime.Recording;

// recording-selection.json (Recording:Tests): the tests a recording run records, as the consuming project's selector
// wrote them. A test is named "<Class>.<Method>" (the class's name without its namespace); Phone marks a test that runs
// on the phone layout only, so a desktop session leaves it out and a phone session takes only such tests. SourceHash goes
// into the test's timeline.json, so a later check can tell whether the recording is still of the test's source; Source
// (the file, relative to the repository root) and Line go there too, for a link to the test; Reason says why the
// selector took the test.
public sealed record RecordingSelection(
    [property: JsonPropertyName("base")] string? Base,
    [property: JsonPropertyName("tests")] IReadOnlyList<RecordingSelection.Entry> Tests)
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public static RecordingSelection Read(IFileSystem fileSystem, string path)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        return JsonSerializer.Deserialize<RecordingSelection>(fileSystem.File.ReadAllText(path), Options)
            ?? throw new InvalidDataException($"{path} holds no recording selection.");
    }

    public void Write(IFileSystem fileSystem, string path)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        fileSystem.File.WriteAllText(path, JsonSerializer.Serialize(this, Options).Replace("\r\n", "\n", StringComparison.Ordinal) + "\n");
    }

    // "<Class>.<Method>" of a test: the class's name without its namespace.
    public static string NameOf(TestIdentity test)
    {
        ArgumentNullException.ThrowIfNull(test);
        var className = test.ClassName[(test.ClassName.LastIndexOf('.') + 1)..];
        return $"{className}.{test.MethodName}";
    }

    // The entry of the test when a session on this layout records it.
    public Entry? Find(TestIdentity test, bool phone)
    {
        var name = NameOf(test);
        return Tests.FirstOrDefault(entry => string.Equals(entry.Test, name, StringComparison.Ordinal) && entry.Phone == phone);
    }

    public sealed record Entry(
        [property: JsonPropertyName("test")] string Test,
        [property: JsonPropertyName("cases")] IReadOnlyList<string> Cases,
        [property: JsonPropertyName("area")] string? Area,
        [property: JsonPropertyName("sourceHash")] string? SourceHash,
        [property: JsonPropertyName("phone")] bool Phone = false,
        [property: JsonPropertyName("reason")] string? Reason = null,
        [property: JsonPropertyName("source")] string? Source = null,
        [property: JsonPropertyName("line")] int? Line = null);
}
