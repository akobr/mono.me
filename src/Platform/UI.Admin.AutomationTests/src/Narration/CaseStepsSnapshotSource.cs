using _42.Testing.UI.Automation;

namespace _42.Platform.UI.Admin.AutomationTests.Narration;

// The cases of case-steps.json as a step source of its system, in memory (CaseStepsSnapshot.StepSource): a case by its
// id in the system's canonical form, as the snapshot has it; no other case.
public sealed class CaseStepsSnapshotSource : ITestCaseStepSource
{
    private readonly IReadOnlyDictionary<string, CaseStepsSnapshot.Case> cases;

    public CaseStepsSnapshotSource(CaseStepsSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        System = snapshot.System ?? string.Empty;
        cases = snapshot.ById;
    }

    public string System { get; }

    public Task<IReadOnlyList<TestCaseStep>> GetStepsAsync(string testCaseId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(testCaseId);
        return Task.FromResult(cases.TryGetValue(testCaseId, out var item) ? Steps(item) : []);
    }

    public Task<TestCaseDetails?> GetCaseAsync(string testCaseId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(testCaseId);
        return Task.FromResult(cases.TryGetValue(testCaseId, out var item) ? new TestCaseDetails(item.Id, null, null, Steps(item)) : null);
    }

    private static IReadOnlyList<TestCaseStep> Steps(CaseStepsSnapshot.Case item)
    {
        return [.. item.Steps.Select(step => new TestCaseStep(step.Number, step.Action, step.Expected))];
    }
}
