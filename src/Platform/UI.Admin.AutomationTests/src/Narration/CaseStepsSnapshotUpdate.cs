using System.Globalization;
using System.IO.Abstractions;
using _42.Testing.UI.Automation.Runtime.TUnit;

namespace _42.Platform.UI.Admin.AutomationTests.Narration;

// Reads the steps of every case the tests link from their case system (Reporting:CaseSystem; by default the one
// configured system that reads cases, Testiny in the recording profile) through its step source, and writes
// case-steps.json in the repository, with the system's name; the cases by the ids of its CanonicalCaseId, each with its
// test (NarratedTest.Name, or the method's name when several variants of one method share the case). A system whose
// cases are files at hand (repository mode) has no snapshot: the narration checks read its files, and the update is
// skipped. Explicit: it runs only when a filter selects it, with the system's settings: for Testiny, Reporting:Testiny
// (BaseUrl, ProjectId; the recording profile has them) and its API key (the user secrets):
// UITESTS_PROFILE=recording dotnet run --project src/Platform/UI.Admin.AutomationTests/src -- --treenode-filter "/*/*/CaseStepsSnapshotUpdate/*"
[Explicit]
[Category(PlatformCategories.Narration)]
[Unreported]
public sealed class CaseStepsSnapshotUpdate
{
    private const string TestsFolder = "src/Platform/UI.Admin.AutomationTests/src/Tests";

    [Test]
    public async Task UpdateCaseSteps(CancellationToken cancellationToken)
    {
        var fileSystem = new FileSystem();
        var repository = NarrationTests.FindRepository(fileSystem) ?? throw new InvalidOperationException("The test assembly runs outside the repository.");
        var caseSystem = ToolSettings.ResolveCaseSystem(ToolSettings.Load());
        if (caseSystem.ReadsLocalCases)
        {
            Skip.Test($"The case system {caseSystem.System} reads its case files at hand, so the narration checks read them and no snapshot is written.");
            return;
        }

        var source = caseSystem.CreateStepSource();
        var projectId = long.TryParse(caseSystem.Section["ProjectId"], NumberStyles.Integer, CultureInfo.InvariantCulture, out var project) ? project : 0;

        var tests = TestNarration.Read(fileSystem, fileSystem.Path.Combine(repository, TestsFolder), caseSystem.CanonicalCaseId);
        var cases = new List<CaseStepsSnapshot.Case>();
        foreach (var linked in tests.SelectMany(test => test.Cases.Select(id => (Id: id, Test: test))).GroupBy(item => item.Id, StringComparer.Ordinal))
        {
            var steps = await source.GetStepsAsync(linked.Key, cancellationToken);
            cases.Add(new CaseStepsSnapshot.Case(linked.Key, TestOf([.. linked.Select(item => item.Test)]), [.. steps.Select(step => new CaseStepsSnapshot.Step(step.Number, step.Action, step.ExpectedResult))]));
        }

        // A case without steps (or one the system did not answer for) keeps the last usable snapshot: nothing is written.
        await Assert.That(cases.Where(item => item.Steps.Count == 0).Select(item => $"{item.Id} ({item.Test})")).IsEmpty();

        var snapshot = new CaseStepsSnapshot(
            caseSystem.System,
            projectId,
            DateTimeOffset.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            [.. cases.OrderBy(item => long.TryParse(item.Id, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) ? number : long.MaxValue).ThenBy(item => item.Id, StringComparer.Ordinal)]);
        snapshot.Write(fileSystem, fileSystem.Path.Combine(repository, CaseStepsSnapshot.RepositoryPath));
    }

    // The test a case names: the test's name, or its method's when several variants of one method share the case.
    private static string TestOf(IReadOnlyList<NarratedTest> tests)
    {
        return tests.Count > 1 && tests.All(test => test.Variant is not null && test.MethodName == tests[0].MethodName) ? tests[0].MethodName : tests[0].Name;
    }
}
