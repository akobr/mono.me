using TUnit.Core;

namespace _42.Testing.UI.Automation.Runtime.TUnit.IntegrationTests.Samples;

// A test of a fixture whose role no pool user has.
[Explicit]
public sealed class NobodySample : AutomationTest
{
    [ClassDataSource<NobodyFixture>(Shared = SharedType.Keyed, Key = NobodyFixture.SharedKey)]
    public required NobodyFixture Shared { get; init; }

    [Test]
    public void One()
    {
        throw new InvalidOperationException("The body of a test of a fixture without a user ran.");
    }
}
