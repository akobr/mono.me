using System.Reflection;
using System.Text;

namespace _42.Platform.Exhibition.Director.Catalog;

// The catalog as it is built into the assembly: every *.json of the folder Scenarios.
public sealed class EmbeddedScenarioSource : IScenarioSource
{
    private const string ResourcePrefix = "Scenarios/";

    public IReadOnlyList<ScenarioFile> Read()
    {
        var assembly = typeof(EmbeddedScenarioSource).Assembly;

        return assembly.GetManifestResourceNames()
            .Where(name => name.StartsWith(ResourcePrefix, StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)
            .Select(name => new ScenarioFile(name[ResourcePrefix.Length..], ReadText(assembly, name)))
            .ToList();
    }

    private static string ReadText(Assembly assembly, string name)
    {
        using var stream = assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"The assembly has no resource '{name}'.");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }
}
