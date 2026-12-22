using TUnit.Core;

namespace _42.Testing.UI.Automation.Runtime.TUnit.IntegrationTests.Samples;

// The second class of the key of SharedSampleA.
[Explicit]
public sealed class SharedSampleB : AutomationTest
{
    [ClassDataSource<SlowFixture>(Shared = SharedType.Keyed, Key = SlowFixture.SharedKey)]
    public required SlowFixture Shared { get; init; }

    [Test]
    public async Task Reads()
    {
        await Assert.That(Shared.Name).IsNotNull();
        await Assert.That(SlowFixture.SetUps).IsEqualTo(1);
    }
}
