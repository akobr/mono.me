using TUnit.Core;

namespace _42.Testing.UI.Automation.Runtime.TUnit.IntegrationTests.Samples;

// The first of two classes that name one key: each test reads the fixture that one set-up made.
[Explicit]
public sealed class SharedSampleA : AutomationTest
{
    [ClassDataSource<SlowFixture>(Shared = SharedType.Keyed, Key = SlowFixture.SharedKey)]
    public required SlowFixture Shared { get; init; }

    [Test]
    public async Task Reads()
    {
        await Assert.That(Shared.Name).IsNotNull();
        await Assert.That(SlowFixture.SetUps).IsEqualTo(1);
    }

    [Test]
    public async Task ReadsAgain()
    {
        await Assert.That(Shared.Name).IsNotNull();
        await Assert.That(SlowFixture.SetUps).IsEqualTo(1);
    }
}
