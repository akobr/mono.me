using System.Collections.Concurrent;
using System.Text;

namespace _42.Testing.UI.Automation.Runtime.Scenarios;

// The JSON models of test classes: <Class>.json next to <Class>.cs, embedded without DependentUpon, so that its resource
// name is the class's full name plus .json while the namespace mirrors the folders (a project embeds all its models with
// <EmbeddedResource Include="Tests\**\*.json" />). The root is an object keyed by the names of the class's test methods,
// each with a non-empty array of variants; a variant is an object whose keys that start with $ are its descriptors and
// whose other keys are its model. Comments and trailing commas are allowed, a key twice in one object is not. The
// reader knows no engine: Runtime.TUnit turns the variants into TUnit's data rows (JsonModels) and into the identities
// of the tests (TestIdentityFactory).
public static class ScenarioModels
{
    private static readonly ConcurrentDictionary<Type, Lazy<ScenarioModelFile?>> Files = new();

    // "<full name of the class>.json"
    public static string ResourceNameOf(Type testClass)
    {
        ArgumentNullException.ThrowIfNull(testClass);
        return $"{testClass.FullName ?? testClass.Name}.json";
    }

    // The models of the class from the resource ResourceNameOf(testClass) of its assembly; null without the resource. The
    // resource is read and checked once per class and the result is kept, an error included: every caller gets the same
    // ScenarioModelException.
    public static ScenarioModelFile? Find(Type testClass)
    {
        ArgumentNullException.ThrowIfNull(testClass);
        return Files.GetOrAdd(testClass, static type => new Lazy<ScenarioModelFile?>(() => Load(type), LazyThreadSafetyMode.ExecutionAndPublication)).Value;
    }

    // Checks the whole file, except the models (ScenarioVariant.Bind binds them to the tests' types), and throws one
    // ScenarioModelException with every problem it found. source is the file's name, e.g. "SchemaRestoreTests.json".
    public static ScenarioModelFile Parse(string json, string source)
    {
        ArgumentNullException.ThrowIfNull(json);
        ArgumentException.ThrowIfNullOrWhiteSpace(source);

        return new ScenarioModelParser(source).Parse(json);
    }

    private static ScenarioModelFile? Load(Type testClass)
    {
        var assembly = testClass.Assembly;
        if (assembly.IsDynamic)
        {
            return null;
        }

        using var stream = assembly.GetManifestResourceStream(ResourceNameOf(testClass));
        if (stream is null)
        {
            return null;
        }

        using var reader = new StreamReader(stream, Encoding.UTF8);
        return Parse(reader.ReadToEnd(), $"{testClass.Name}.json");
    }
}
