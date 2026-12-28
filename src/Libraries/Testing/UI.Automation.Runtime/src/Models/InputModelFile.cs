using System.Text.Json;
using System.Text.Json.Serialization;

namespace _42.Testing.UI.Automation.Runtime.Models;

// input.json of an attempt: the test, its model as declared (null for a test without JSON models), the placeholders and
// the values they took, and the facts of the run.
public sealed record InputModelFile(
    ModelTest Test,
    int Attempt,
    InputModelFile.DeclaredModel? Model,
    IReadOnlyDictionary<string, string> Placeholders,
    InputModelFile.RunFacts Run)
{
    public const string FileName = "input.json";

    public const string SchemaName = "42.ui-automation.input.v1";

    // The fixed fields of run; the names of the target are the others.
    internal static readonly IReadOnlyList<string> RunFields = ["runId", "seed", "testSeed", "profile", "target", "user"];

    [JsonPropertyOrder(-1)]
    public string Schema { get; init; } = SchemaName;

    // A file of this schema, tolerant of properties it does not know; another schema, or a file that is no input model,
    // is an InvalidDataException. So is a file without the test, the placeholders, the value of one of them or the facts of
    // the run. The values of the target's names (RunFacts.Names) are JsonElements then.
    public static InputModelFile Read(string json)
    {
        var root = ModelTest.ReadSchema(json, SchemaName, FileName);
        InputModelFile? file;
        try
        {
            file = root.Deserialize<InputModelFile>(ModelTest.ReadOptions);
        }
        catch (Exception exception) when (exception is JsonException or ArgumentException or InvalidOperationException)
        {
            throw new InvalidDataException($"{FileName} is no input model: {exception.Message}", exception);
        }

        return file switch
        {
            null or { Test: null } => throw new InvalidDataException($"{FileName} holds no test."),
            { Placeholders: null } => throw new InvalidDataException($"{FileName} holds no placeholders."),
            _ when file.Placeholders.Any(pair => pair.Value is null) => throw new InvalidDataException($"{FileName} holds a placeholder without a value."),
            { Run: null } => throw new InvalidDataException($"{FileName} holds no run."),
            _ => file,
        };
    }

    public string Write(Func<string?, string>? redact = null)
    {
        return ModelTest.Write(this, redact);
    }

    // The variant as its file declares it, with its placeholders: Resource is the class's model file
    // (<namespace>.<Class>.json), Hash its ModelHash, Value its model with $shared merged in.
    public sealed record DeclaredModel(string Resource, string Method, string Name, string Hash, JsonElement Value);

    // The run's id, the session's seed and the test's (SeededData.Seed), the profile, the target without its user info
    // and query, the leased user's Fingerprint (never the e-mail address), and one field per name of the target.
    public sealed record RunFacts(string RunId, int Seed, int TestSeed, string? Profile, string? Target, string? User)
    {
        [JsonExtensionData]
        public Dictionary<string, object?> Names { get; init; } = new(StringComparer.Ordinal);
    }
}
