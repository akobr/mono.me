namespace _42.Testing.UI.Automation.Reporting.Repository;

// The cases of the repository for the chapter cards and timelines of recordings and for the tools around a suite: a link's
// id finds its case by the case's id or an alias (RepositoryCaseCatalog.Find), and the case is named by its own id, with
// its title, its steps, its link (CaseUrlTemplate) and its ## Preconditions. The case files are read once, at the first
// ask. A file whose front matter does not parse gives its file name's case without a title and steps; an id of no file
// has no case.
public sealed class RepositoryStepSource : ILocalTestCaseStepSource
{
    private readonly Lazy<RepositoryCaseCatalog> cases;
    private readonly RepositoryOptions options;

    public RepositoryStepSource(Func<RepositoryCaseCatalog> cases, RepositoryOptions options)
    {
        ArgumentNullException.ThrowIfNull(cases);
        ArgumentNullException.ThrowIfNull(options);

        this.cases = new Lazy<RepositoryCaseCatalog>(cases);
        this.options = options;
    }

    public RepositoryStepSource(RepositoryCaseCatalog cases, RepositoryOptions options)
        : this(() => cases, options)
    {
        ArgumentNullException.ThrowIfNull(cases);
    }

    public string System => RepositoryProvider.SystemName;

    // The parsed case files, read at the first ask.
    public RepositoryCaseCatalog Cases => cases.Value;

    // The id of the case that has the id or alias (an alias to its case's id, e.g. SCH-TYP-06 for 491), and the id of
    // the file named after it whose front matter is not usable; null for an id of no file.
    public string? FindCaseId(string id)
    {
        ArgumentNullException.ThrowIfNull(id);

        var catalog = cases.Value;
        return catalog.Find(id)?.Id ?? (catalog.FindBroken(id) is { } broken ? RepositoryCases.IdOfFile(broken.Path) : null);
    }

    public async Task<IReadOnlyList<TestCaseStep>> GetStepsAsync(string testCaseId, CancellationToken cancellationToken = default)
    {
        return (await GetCaseAsync(testCaseId, cancellationToken))?.Steps ?? [];
    }

    public Task<TestCaseDetails?> GetCaseAsync(string testCaseId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(testCaseId);
        cancellationToken.ThrowIfCancellationRequested();

        var catalog = cases.Value;
        if (catalog.Find(testCaseId) is { } testCase)
        {
            return Task.FromResult<TestCaseDetails?>(new TestCaseDetails(testCase.Id, testCase.Title, options.FormatCaseUrl(testCase), testCase.Steps, testCase.Preconditions));
        }

        return Task.FromResult(catalog.FindBroken(testCaseId) is { } broken
            ? new TestCaseDetails(RepositoryCases.IdOfFile(broken.Path), null, null, [])
            : null);
    }
}
