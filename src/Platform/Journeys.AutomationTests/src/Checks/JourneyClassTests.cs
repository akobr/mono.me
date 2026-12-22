using _42.Testing.UI.Automation.Runtime.TUnit;

namespace _42.Platform.Journeys.AutomationTests.Checks;

// Every test class below Tests/ derives from JourneyTest, which carries the category Journey and the limiter of the
// journeys: a class that derives from UiTest alone would run in a run of the checks, and beside other journeys without
// the limit. Plain TUnit test, no target.
[Category(JourneyCategories.Checks)]
[Unreported]
public sealed class JourneyClassTests
{
    [Test]
    public async Task EveryJourney_DerivesFromJourneyTest()
    {
        var classes = CaseFiles.TestClasses(typeof(JourneyClassTests).Assembly);
        var others = classes.Where(type => !type.IsSubclassOf(typeof(JourneyTest))).Select(type => type.FullName).ToList();

        await Assert.That(classes).IsNotEmpty().Because($"Tests/ ({CaseFiles.TestsNamespace}) has the journeys");
        if (others.Count > 0)
        {
            Assert.Fail($"{others.Count} test class(es) of Tests/ do not derive from JourneyTest:\n  {string.Join("\n  ", others)}");
        }
    }
}
