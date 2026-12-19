namespace _42.Testing.UI.Automation.Runtime.Scenarios;

// The JSON models of one test class, as ScenarioModels read them: the methods in the order of the file, and the variants
// of each method in the order of its array.
public sealed class ScenarioModelFile
{
    private readonly IReadOnlyDictionary<string, IReadOnlyList<ScenarioVariant>> variants;

    internal ScenarioModelFile(string source, IReadOnlyList<string> methods, IReadOnlyDictionary<string, IReadOnlyList<ScenarioVariant>> variants)
    {
        Source = source;
        Methods = methods;
        this.variants = variants;
    }

    // The file's name, e.g. "SchemaRestoreTests.json".
    public string Source { get; }

    // The keys of the root, in the order of the file.
    public IReadOnlyList<string> Methods { get; }

    // Empty when the file has no key of the method.
    public IReadOnlyList<ScenarioVariant> VariantsOf(string method)
    {
        ArgumentNullException.ThrowIfNull(method);
        return variants.TryGetValue(method, out var found) ? found : [];
    }
}
