namespace _42.Testing.UI.Automation;

// Reads the steps of a case from a test case management system, e.g. for the chapter cards and the timeline of a
// recording: each step's action and expected result. An empty list for a case without steps; throws when the system
// cannot be read (the caller decides whether that matters).
public interface ITestCaseStepSource
{
    // The system the case ids belong to, as in TestCaseLink.System and Reporting:<System>.
    string System { get; }

    Task<IReadOnlyList<TestCaseStep>> GetStepsAsync(string testCaseId, CancellationToken cancellationToken = default);

    // The case with its title and the link of its page, for the timeline of a recording; null when the system has no
    // such case. By default the steps alone.
    async Task<TestCaseDetails?> GetCaseAsync(string testCaseId, CancellationToken cancellationToken = default)
    {
        return new TestCaseDetails(testCaseId, null, null, await GetStepsAsync(testCaseId, cancellationToken));
    }
}
