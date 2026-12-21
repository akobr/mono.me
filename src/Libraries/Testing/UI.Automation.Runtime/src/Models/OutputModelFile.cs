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
    // is an InvalidDataException.
    public static OutputModelFile Read(string json)
    {
        var root = ModelTest.ReadSchema(json, SchemaName, FileName);
        try
        {
            return root.Deserialize<OutputModelFile>(ModelTest.FileOptions) ?? throw new InvalidDataException($"{FileName} holds no output model.");
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"{FileName} is no output model: {exception.Message}", exception);
        }
    }

    public string Write(Func<string?, string>? redact = null)
    {
        return ModelTest.Write(this, redact);
    }
}
