using _42.Platform.Exhibition.Director.Catalog;

namespace _42.Platform.Exhibition.Director.UnitTests.Support;

// A catalog that a test hands to the service in place of the embedded one.
internal sealed class FixedScenarioSource(IReadOnlyList<ScenarioFile> files) : IScenarioSource
{
    public IReadOnlyList<ScenarioFile> Read()
    {
        return files;
    }
}
