namespace _42.Testing.UI.Automation;

// A step source whose cases are files at hand, read without a service or a secret, e.g. the case files of repository
// mode (its provider says so with ITestCaseStepSourceProvider.ReadsLocalCases). The tools around a suite read the cases
// from it in place of a snapshot (the narration checks), and name a case by its own id whichever of its ids or aliases a
// test links (FindCaseId): the case selection, the case snapshot and the freshness check of recordings.
public interface ILocalTestCaseStepSource : ITestCaseStepSource
{
    // The id of the case that has the id or the alias, e.g. SCH-TYP-06 for 491 (links: { testiny: 491 }); null when no
    // case has it.
    string? FindCaseId(string id);
}
