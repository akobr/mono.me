using System.IO.Abstractions;

namespace _42.Platform.UI.Admin.AutomationTests.Narration;

// The check of a pull request: does the newest recording of each test it changed or that reaches code it changed
// (RecordingSelector.Changed against RECORDING_BASE, origin/main by default) show the test's source as it is? It reads
// the recordings of the test's case and variant through the recording source of the case system (Reporting:CaseSystem;
// by default the one configured system that reads cases, Testiny in the recording profile), compares the test's source
// hash with the sourceHash of the timeline of the newest complete set, and for a test that reaches changed code asks git
// whether that code differs since the set's commit (RecordingFreshness, RecordingSelector.ChangedSince). A missing or
// older recording is a warning (a GitHub annotation line in RECORDING_WARNINGS, and the test's output), never a failure:
// one per case of a test that changed, and one for all the tests that only use changed code. Explicit: it runs only when
// a filter selects it, with the case system's settings: for Testiny, Reporting:Testiny (the recording profile) and its
// API key; for the recording store, Reporting:CaseSystem naming a system that reads it, and Recording:Store.
[Explicit]
[Category(PlatformCategories.Narration)]
public sealed class RecordingFreshnessCheck
{
    [Test]
    public async Task ChangedTests_HaveCurrentRecordings(CancellationToken cancellationToken)
    {
        var fileSystem = new FileSystem();
        var repository = NarrationTests.FindRepository(fileSystem) ?? throw new InvalidOperationException("The test assembly runs outside the repository.");
        var caseSystem = ToolSettings.ResolveCaseSystem(ToolSettings.Load());
        var recordings = caseSystem.CreateRecordingSource();

        var baseRef = Environment.GetEnvironmentVariable("RECORDING_BASE") ?? "origin/main";
        var selector = new RecordingSelector(fileSystem, repository, caseSystem.CanonicalCaseId);
        var changed = selector.Changed(baseRef);
        var warnings = await RecordingFreshness.WarningsAsync(recordings, caseSystem.CanonicalCaseId, changed.Tests, selector.ChangedSince, cancellationToken);

        if (Environment.GetEnvironmentVariable("RECORDING_WARNINGS") is { Length: > 0 } output)
        {
            fileSystem.File.WriteAllLines(output, warnings);
        }

        foreach (var warning in warnings)
        {
            Console.WriteLine(warning);
        }

        await Assert.That(warnings.Count).IsGreaterThanOrEqualTo(0);
    }
}
