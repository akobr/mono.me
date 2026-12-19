namespace _42.Testing.UI.Automation.Runtime.UnitTests.Scenarios.Fixtures;

// A test class with its JSON models embedded next to it (ModelledTests.json).
public sealed class ModelledTests
{
    public void Restore(SampleModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
    }
}
