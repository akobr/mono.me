using _42.Testing.UI.Automation.Runtime.TUnit;

namespace _42.Platform.Journeys.AutomationTests.Checks;

// Every test class below Tests/ derives from JourneyTest, which carries the category Journey and the limiter of the
// journeys: a class that derives from UiTest alone would be left out of a run of Category=Journey (the default filter of
// the workflow), and in a run without a filter it would run beside other journeys without the limit. The same holds for
// every AutomationTest anywhere in the assembly: it drives a browser or leases a pool user, so it is a journey. Plain
// TUnit tests, no target.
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

    // Also outside Tests/, where CaseFiles.TestClasses does not look: a UiTest, or an AutomationTest without a browser.
    [Test]
    public void EveryAutomationTest_DerivesFromJourneyTest()
    {
        var others = typeof(JourneyClassTests).Assembly.GetTypes()
            .Where(type => type is { IsClass: true, IsAbstract: false } && type.IsSubclassOf(typeof(AutomationTest)) && !type.IsSubclassOf(typeof(JourneyTest)))
            .Select(type => type.FullName)
            .Order(StringComparer.Ordinal)
            .ToList();

        if (others.Count > 0)
        {
            Assert.Fail($"{others.Count} class(es) derive from AutomationTest but not from JourneyTest:\n  {string.Join("\n  ", others)}");
        }
    }

    // A file directly in Tests/ is below Tests/ too; a namespace that only starts with the same letters is not.
    [Test]
    [Arguments(CaseFiles.TestsNamespace, true)]
    [Arguments(CaseFiles.TestsNamespace + ".Configurations", true)]
    [Arguments(CaseFiles.TestsNamespace + "Extra", false)]
    [Arguments("_42.Platform.Journeys.AutomationTests.Checks", false)]
    [Arguments(null, false)]
    public async Task TheNamespaceOfTests_AndOfItsFolders_IsBelowTests(string? ns, bool below)
    {
        await Assert.That(CaseFiles.IsBelowTests(ns)).IsEqualTo(below);
    }
}
