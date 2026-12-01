using System.Text.Json.Nodes;

using _42.Platform.Exhibition.Director.Catalog;

namespace _42.Platform.Exhibition.Director.UnitTests.Support;

// The catalog as the Director embeds it, and copies of its files that a test breaks.
internal static class TestCatalog
{
    public static ScenarioCatalog Embedded { get; } = ScenarioCatalog.Load(new EmbeddedScenarioSource().Read());

    public static IReadOnlyList<ScenarioFile> Files()
    {
        return new EmbeddedScenarioSource().Read();
    }

    // The files with one of them changed. The change gets the root of the file; a null root removes nothing.
    public static IReadOnlyList<ScenarioFile> With(string fileName, Action<JsonNode> change)
    {
        return Files()
            .Select(file =>
            {
                if (file.Name != fileName)
                {
                    return file;
                }

                var root = JsonNode.Parse(file.Content)!;
                change(root);
                return new ScenarioFile(file.Name, root.ToJsonString());
            })
            .ToList();
    }

    public static IReadOnlyList<ScenarioFile> WithText(string fileName, string content)
    {
        return [.. Files().Where(file => file.Name != fileName), new ScenarioFile(fileName, content)];
    }

    public static IReadOnlyList<ScenarioFile> Without(string fileName)
    {
        return Files().Where(file => file.Name != fileName).ToList();
    }
}
