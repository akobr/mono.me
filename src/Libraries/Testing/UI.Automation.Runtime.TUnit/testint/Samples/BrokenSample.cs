using TUnit.Core;

namespace _42.Testing.UI.Automation.Runtime.TUnit.IntegrationTests.Samples;

// Two tests of a fixture whose set-up throws: neither body runs.
[Explicit]
public sealed class BrokenSample : AutomationTest
{
    [ClassDataSource<BrokenFixture>(Shared = SharedType.Keyed, Key = BrokenFixture.SharedKey)]
    public required BrokenFixture Shared { get; init; }

    [Test]
    public void One()
    {
        throw new InvalidOperationException("The body of a test of a broken fixture ran.");
    }

    [Test]
    public void Two()
    {
        throw new InvalidOperationException("The body of a test of a broken fixture ran.");
    }
}
