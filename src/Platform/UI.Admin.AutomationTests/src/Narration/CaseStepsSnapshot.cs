using System.Globalization;
using System.IO.Abstractions;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using _42.Testing.UI.Automation;

namespace _42.Platform.UI.Admin.AutomationTests.Narration;

// case-steps.json: the steps of the cases of the tests, as their case system (Reporting:CaseSystem, Testiny) had them
// when it was last read (CaseStepsSnapshotUpdate), so the narration checks and the agents who narrate a test have them
// without the system. System names the case system, whose NormalizeCaseId gives the ids of the cases; Project is its
// project (Reporting:<System>:ProjectId, Testiny's), 0 for a system without one.
public sealed record CaseStepsSnapshot(
    [property: JsonPropertyName("system")] string? System,
    [property: JsonPropertyName("project")] long Project,
    [property: JsonPropertyName("readOn")] string ReadOn,
    [property: JsonPropertyName("cases")] IReadOnlyList<CaseStepsSnapshot.Case> Cases)
{
    public const string FileName = "case-steps.json";

    // The file in the repository: src/Platform/UI.Admin.AutomationTests/src/Narration/case-steps.json.
    public const string RepositoryPath = "src/Platform/UI.Admin.AutomationTests/src/Narration/" + FileName;

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public IReadOnlyDictionary<string, Case> ById => Cases.ToDictionary(item => item.Id, StringComparer.Ordinal);

    public static CaseStepsSnapshot Read(IFileSystem fileSystem, string path)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        return JsonSerializer.Deserialize<CaseStepsSnapshot>(fileSystem.File.ReadAllText(path), Options)
            ?? throw new InvalidDataException($"{path} holds no snapshot.");
    }

    // The snapshot as a step source of its system, in memory: a case of the snapshot with its steps, null for another.
    public ITestCaseStepSource StepSource()
    {
        return new CaseStepsSnapshotSource(this);
    }

    // Indented, with each step on one line, so the file stays small and a changed step is a one-line diff.
    public void Write(IFileSystem fileSystem, string path)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        string Text(string? value) => JsonSerializer.Serialize(value, Options);

        var json = new StringBuilder();
        json.Append("{\n  \"system\": ").Append(Text(System))
            .Append(",\n  \"project\": ").Append(Project.ToString(CultureInfo.InvariantCulture))
            .Append(",\n  \"readOn\": ").Append(Text(ReadOn))
            .Append(",\n  \"cases\": [");
        for (var index = 0; index < Cases.Count; index++)
        {
            var item = Cases[index];
            json.Append(index == 0 ? "\n" : ",\n")
                .Append("    {\n      \"id\": ").Append(Text(item.Id))
                .Append(",\n      \"test\": ").Append(Text(item.Test))
                .Append(",\n      \"steps\": [");
            for (var number = 0; number < item.Steps.Count; number++)
            {
                var step = item.Steps[number];
                json.Append(number == 0 ? "\n" : ",\n")
                    .Append("        { \"number\": ").Append(step.Number.ToString(CultureInfo.InvariantCulture))
                    .Append(", \"action\": ").Append(Text(step.Action))
                    .Append(", \"expected\": ").Append(Text(step.Expected))
                    .Append(" }");
            }

            json.Append(item.Steps.Count == 0 ? "]\n    }" : "\n      ]\n    }");
        }

        json.Append(Cases.Count == 0 ? "]\n}\n" : "\n  ]\n}\n");
        fileSystem.File.WriteAllText(path, json.ToString());
    }

    // A case: its id in the case system's canonical form, its test (<Class>.<Method>) and its steps.
    public sealed record Case(
        [property: JsonPropertyName("id")] string Id,
        [property: JsonPropertyName("test")] string Test,
        [property: JsonPropertyName("steps")] IReadOnlyList<Step> Steps);

    public sealed record Step(
        [property: JsonPropertyName("number")] int Number,
        [property: JsonPropertyName("action")] string Action,
        [property: JsonPropertyName("expected")] string? Expected);
}
