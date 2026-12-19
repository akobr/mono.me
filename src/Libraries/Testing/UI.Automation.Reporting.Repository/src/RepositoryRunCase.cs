namespace _42.Testing.UI.Automation.Reporting.Repository;

// A case in the summary of a run: the case, the tests of the run that link it, the worst outcome of their reports (null
// when none was reported) and its recording sets in the store, newest first.
internal sealed record RepositoryRunCase(RepositoryCase Case, IReadOnlyList<TestIdentity> Tests, TestOutcome? Outcome, IReadOnlyList<RecordingSet> Sets);
