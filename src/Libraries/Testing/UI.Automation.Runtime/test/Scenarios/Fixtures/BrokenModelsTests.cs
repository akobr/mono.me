namespace _42.Testing.UI.Automation.Runtime.UnitTests.Scenarios.Fixtures;

// A test class whose embedded JSON models do not parse (BrokenModelsTests.json).
public sealed class BrokenModelsTests
{
    public void Restore(SampleModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
    }
}
