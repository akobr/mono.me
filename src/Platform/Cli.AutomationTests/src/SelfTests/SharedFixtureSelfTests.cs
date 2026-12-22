using _42.Platform.Cli.AutomationTests.Fixtures;
using _42.Platform.Cli.AutomationTests.Tests.Annotations;
using _42.Testing.UI.Automation.Runtime.TUnit;

namespace _42.Platform.Cli.AutomationTests.SelfTests;

// How the test classes of the suite take their shared fixtures (SharedFixtureRules), without a target: never through a
// constructor, and each fixture property with [ClassDataSource<T>(Shared = SharedType.Keyed, Key = "…")]. It reads the
// attributes, so no fixture is created.
[Category(CliCategories.SelfTest)]
public sealed class SharedFixtureSelfTests
{
    [Test]
    public async Task TheTestClasses_TakeTheirSharedFixturesThroughKeyedProperties()
    {
        var problems = SharedFixtureRules.Check(typeof(CliTest).Assembly);

        if (problems.Count > 0)
        {
            Assert.Fail($"{problems.Count} problem(s) of how the test classes take their shared fixtures:\n  {string.Join("\n  ", problems)}");
        }

        await Assert.That(problems).IsEmpty();
    }

    // The five query cases read one fixture, which the plan of a run lists at each of them.
    [Test]
    public async Task TheQueryCases_ReadTheAnnotationQueries()
    {
        await Assert.That(SharedFixtureRules.KeysOf(typeof(AnnotationQueryTests))).IsEquivalentTo(new[] { AnnotationQueriesFixture.SharedKey });
        await Assert.That(SharedFixtureRules.KeysOf(typeof(AnnotationListTests))).IsEmpty();
    }
}
