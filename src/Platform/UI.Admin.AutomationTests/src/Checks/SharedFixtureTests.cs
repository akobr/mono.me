using _42.Testing.UI.Automation.Runtime.TUnit;

namespace _42.Platform.UI.Admin.AutomationTests.Checks;

// How the test classes of the suite take their shared fixtures (SharedFixtureRules): never through a constructor, and
// each fixture property with [ClassDataSource<T>(Shared = SharedType.Keyed, Key = "…")]. A plain TUnit test, no target;
// it reads the attributes, so no fixture is created.
[Category(PlatformCategories.Checks)]
[Unreported]
public sealed class SharedFixtureTests
{
    [Test]
    public async Task TheTestClasses_TakeTheirSharedFixturesThroughKeyedProperties()
    {
        var problems = SharedFixtureRules.Check(typeof(PlatformAutomationSetup).Assembly);

        if (problems.Count > 0)
        {
            Assert.Fail($"{problems.Count} problem(s) of how the test classes take their shared fixtures:\n  {string.Join("\n  ", problems)}");
        }

        await Assert.That(problems).IsEmpty();
    }
}
