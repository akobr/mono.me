using System.Text.Json;
using System.Text.Json.Serialization;

namespace _42.Testing.UI.Automation.Runtime.Models;

// output.json of an attempt: the test, its layout (desktop or phone for a test with a page, else null), its outcome and
// per step what the product answered (OutputModel).
public sealed record OutputModelFile(
    ModelTest Test,
    int Attempt,
    string? Layout,
    TestOutcome Outcome,
    IReadOnlyList<OutputStep> Steps)
{
    public const string FileName = "output.json";

    public const string SchemaName = "42.ui-automation.output.v1";

    public const string DesktopLayout = "desktop";

    public const string PhoneLayout = "phone";

    [JsonPropertyOrder(-1)]
    public string Schema { get; init; } = SchemaName;

    // A file of this schema, tolerant of properties it does not know; another schema, or a file that is no output model,
    // is an InvalidDataException. So is a file without a member a reader needs: the test with its id, class, method,
    // display name and cases, and the steps with their titles and observations.
    public static OutputModelFile Read(string json)
    {
        var root = ModelTest.ReadSchema(json, SchemaName, FileName);
        OutputModelFile? file;
        try
        {
            file = root.Deserialize<OutputModelFile>(ModelTest.ReadOptions);
        }
        catch (Exception exception) when (exception is JsonException or ArgumentException or InvalidOperationException)
        {
            throw new InvalidDataException($"{FileName} is no output model: {exception.Message}", exception);
        }

        return ProblemOf(file) is { } problem ? throw new InvalidDataException($"{FileName} {problem}.") : file!;
    }

    public string Write(Func<string?, string>? redact = null)
    {
        return ModelTest.Write(this, redact);
    }

    // What a read file lacks; null for a whole one. The deserializer leaves a missing member null.
    private static string? ProblemOf(OutputModelFile? file)
    {
        if (file is null)
        {
            return "holds no output model";
        }

        if (file.Test is null)
        {
            return "holds no test";
        }

        if (file.Test is not { Id: not null, Class: not null, Method: not null, DisplayName: not null, Cases: not null })
        {
            return "has a test without its id, class, method, display name or cases";
        }

        if (file.Test.Cases.Any(link => link?.Id is null))
        {
            return "has a case of the test without its id";
        }

        if (file.Steps is null)
        {
            return "holds no steps";
        }

        return file.Steps.Any(step => step is not { Title: not null, Observations: not null })
            ? "has a step without its title or observations"
            : null;
    }
}
