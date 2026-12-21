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
