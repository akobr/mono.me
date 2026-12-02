using _42.Testing.UI.Automation.Reporting.Testiny.Api;

namespace _42.Testing.UI.Automation.Reporting.Testiny;

// The steps of the cases of one Testiny project (Reporting:Testiny:ProjectId), for the chapter cards and timelines of
// recordings: POST /testcase/find with the case's values, read by TestinySteps. A case id that is not a number, or a
// case the project does not have, has no steps.
public sealed class TestinyStepSource : ITestCaseStepSource
{
    private readonly TestinyClient client;
    private readonly long projectId;

    public TestinyStepSource(TestinyClient client, long projectId)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentOutOfRangeException.ThrowIfLessThan(projectId, 1);

        this.client = client;
        this.projectId = projectId;
    }

    public string System => TestinyTestRunReporter.SystemName;

    public async Task<IReadOnlyList<TestCaseStep>> GetStepsAsync(string testCaseId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(testCaseId);

        if (!TestinyCaseIds.TryParse(testCaseId, out var id))
        {
            return [];
        }

        var testCase = await client.GetTestCaseAsync(projectId, id, cancellationToken);
        return testCase is null ? [] : TestinySteps.Parse(testCase);
    }
}
