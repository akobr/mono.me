using System.Text.Json;
using _42.Testing.UI.Automation.Reporting.Testiny.Api;

namespace _42.Testing.UI.Automation.Reporting.Testiny;

// The cases of one Testiny project (Reporting:Testiny:ProjectId), for the chapter cards and timelines of recordings:
// POST /testcase/find with the case's values, read by TestinySteps, with the case's title and its link
// (CaseUrlTemplate; the project's key is read once, GET /project/{id}). A case id that is not a number, or a case the
// project does not have, has no steps. A link that cannot be made (no project key) is left out; it never fails. A case
// can also be read as markdown, with its precondition (GetCaseMarkdownAsync), e.g. to move it into a case file of
// repository mode.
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

        return new TestCaseDetails(testCaseId, testCase.Title, await UrlOfAsync(id, cancellationToken), TestinySteps.Parse(testCase));
    }

    // The case with its precondition, and its precondition and steps as markdown (TestinySteps): the marks of the
    // leaves kept, the blocks of the precondition separated by a blank line and the paragraphs of a step's cell by a new
    // line; null as for GetCaseAsync.
    public async Task<TestinyCaseMarkdown?> GetCaseMarkdownAsync(string testCaseId, CancellationToken cancellationToken = default)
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

        var precondition = TestinySteps.Markdown(testCase.PreconditionText);
        return new TestinyCaseMarkdown(
            testCaseId,
            testCase.Title,
            await UrlOfAsync(id, cancellationToken),
            precondition.Length == 0 ? null : precondition,
            TestinySteps.Parse(testCase, markdown: true));
    }

    private async Task<Uri?> UrlOfAsync(long id, CancellationToken cancellationToken)
    {
        var usesKey = options.CaseUrlTemplate?.Contains("{ProjectKey}", StringComparison.OrdinalIgnoreCase) == true;
        var key = usesKey ? await projectKey.Value.WaitAsync(cancellationToken) : null;
        return options.FormatCaseUrl(id, key);
    }

    // Null when the project cannot be read: the cases then have no link.
    private async Task<string?> ReadProjectKeyAsync()
    {
        try
        {
            return (await client.GetProjectAsync(options.ProjectId, CancellationToken.None)).ProjectKey;
        }
        catch (Exception exception) when (exception is TestinyApiException or TestinyTransientException or HttpRequestException or TaskCanceledException or JsonException or InvalidDataException)
        {
            return null;
        }
    }
}
