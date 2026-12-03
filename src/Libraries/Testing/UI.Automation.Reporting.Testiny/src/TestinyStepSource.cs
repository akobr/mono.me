using System.Text.Json;
using _42.Testing.UI.Automation.Reporting.Testiny.Api;

namespace _42.Testing.UI.Automation.Reporting.Testiny;

// The cases of one Testiny project (Reporting:Testiny:ProjectId), for the chapter cards and timelines of recordings:
// POST /testcase/find with the case's values and its folder, read by TestinySteps, with the case's title and its link
// (CaseUrlTemplate; the project's key is read once, GET /project/{id}). A case id that is not a number, or a case the
// project does not have, has no steps. A link that cannot be made (no key, no folder) is left out; it never fails.
public sealed class TestinyStepSource : ITestCaseStepSource
{
    private readonly TestinyClient client;
    private readonly TestinyOptions options;
    private readonly Lazy<Task<string?>> projectKey;

    public TestinyStepSource(TestinyClient client, TestinyOptions options)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentOutOfRangeException.ThrowIfLessThan(options.ProjectId, 1);

        this.client = client;
        this.options = options;
        projectKey = new Lazy<Task<string?>>(ReadProjectKeyAsync);
    }

    public string System => TestinyTestRunReporter.SystemName;

    public async Task<IReadOnlyList<TestCaseStep>> GetStepsAsync(string testCaseId, CancellationToken cancellationToken = default)
    {
        return (await GetCaseAsync(testCaseId, cancellationToken))?.Steps ?? [];
    }

    public async Task<TestCaseDetails?> GetCaseAsync(string testCaseId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(testCaseId);

        if (!TestinyCaseIds.TryParse(testCaseId, out var id))
        {
            return null;
        }

        var testCase = await client.GetTestCaseAsync(options.ProjectId, id, cancellationToken);
        if (testCase is null)
        {
            return null;
        }

        var usesKey = options.CaseUrlTemplate?.Contains("{ProjectKey}", StringComparison.OrdinalIgnoreCase) == true;
        var key = usesKey ? await projectKey.Value.WaitAsync(cancellationToken) : null;
        return new TestCaseDetails(testCaseId, testCase.Title, options.FormatCaseUrl(id, key, testCase.FolderId()), TestinySteps.Parse(testCase));
    }

    // Null when the project cannot be read: the cases then have no link.
    private async Task<string?> ReadProjectKeyAsync()
    {
        try
        {
            return (await client.GetProjectAsync(options.ProjectId, CancellationToken.None)).ProjectKey;
        }
        catch (Exception exception) when (exception is TestinyApiException or TestinyTransientException or HttpRequestException or TaskCanceledException or JsonException)
        {
            return null;
        }
    }
}
