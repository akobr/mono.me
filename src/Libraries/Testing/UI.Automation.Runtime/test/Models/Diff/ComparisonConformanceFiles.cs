using System.Text.Json.Nodes;

namespace _42.Testing.UI.Automation.Runtime.UnitTests.Models.Diff;

// The conformance suite of comparing two recordings, src/Libraries/Testing/conformance, embedded as Conformance/<path>:
// suite.json, the schemas, the vector files that suite.json lists with their kind, and the recordings they compare.
internal static class ComparisonConformanceFiles
{
    public const string Manifest = "suite.json";

    public const string RecordingFolder = "recordings/";

    public const string SchemaFolder = "schema/";

    private const string Prefix = "Conformance/";

    // The logical names hold the separator of the OS that built the tests.
    private static readonly Dictionary<string, string> Resources = typeof(ComparisonConformanceFiles).Assembly.GetManifestResourceNames()
        .Where(name => name.Replace('\\', '/').StartsWith(Prefix, StringComparison.Ordinal))
        .ToDictionary(name => name.Replace('\\', '/')[Prefix.Length..], StringComparer.Ordinal);

    // Every embedded path, schemas, recordings and manifest included.
    public static IReadOnlyCollection<string> Embedded => Resources.Keys;

    // The files of suite.json with their kind.
    public static IReadOnlyList<(string Path, string Kind)> Listed()
    {
        return [.. Read(Manifest)["files"]!.AsArray().Select(file => (file!["path"]!.GetValue<string>(), file["kind"]!.GetValue<string>()))];
    }

    // The path and the name of each vector of a kind.
    public static TheoryData<string, string> Vectors(string kind)
    {
        var vectors = new TheoryData<string, string>();
        foreach (var (path, _) in Listed().Where(file => file.Kind == kind))
        {
            foreach (var vector in Read(path)["vectors"]!.AsArray())
            {
                vectors.Add(path, vector!["name"]!.GetValue<string>());
            }
        }

        return vectors;
    }

    public static JsonObject Vector(string path, string name)
    {
        return Read(path)["vectors"]!.AsArray().Select(vector => vector!.AsObject()).Single(vector => vector["name"]!.GetValue<string>() == name);
    }

    public static JsonObject Read(string path)
    {
        return JsonNode.Parse(ReadText(path))!.AsObject();
    }

    public static string ReadText(string path)
    {
        var resource = Resources.GetValueOrDefault(path) ?? throw new InvalidOperationException($"The conformance file {path} is not embedded.");
        using var stream = typeof(ComparisonConformanceFiles).Assembly.GetManifestResourceStream(resource)!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
