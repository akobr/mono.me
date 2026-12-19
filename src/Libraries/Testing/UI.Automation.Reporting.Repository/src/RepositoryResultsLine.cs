namespace _42.Testing.UI.Automation.Reporting.Repository;

// One line of a run's results.jsonl in the store, in the runtime's format: Kind "run" with the run and the planned tests
// (the first line), or "result" with one report; the case links name the cases of the repository by their ids.
internal sealed record RepositoryResultsLine(
    string Kind,
    TestRunDescriptor? Run = null,
    IReadOnlyList<TestIdentity>? PlannedTests = null,
    TestResultReport? Result = null)
{
    public const string RunKind = "run";

    public const string ResultKind = "result";
}
