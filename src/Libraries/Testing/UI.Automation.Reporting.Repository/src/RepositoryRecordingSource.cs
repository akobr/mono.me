namespace _42.Testing.UI.Automation.Reporting.Repository;

// Reads back the recordings of a case from the recording store, e.g. for the freshness check of recordings: the id finds
// its case (by id or alias; an id of no case file is taken as it is), and the sets of the case's folder are listed newest
// first (RecordingStoreSets.ListAsync); a file's Locator is its path in the store.
public sealed class RepositoryRecordingSource : ITestRecordingSource
{
    private readonly IRecordingStore store;
    private readonly Lazy<RepositoryCaseCatalog> cases;

    public RepositoryRecordingSource(IRecordingStore store, Func<RepositoryCaseCatalog> cases)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(cases);

        this.store = store;
        this.cases = new Lazy<RepositoryCaseCatalog>(cases);
    }

    public string System => RepositoryProvider.SystemName;

    public async Task<IReadOnlyList<RecordingSet>> ListAsync(string caseId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(caseId);

        var id = cases.Value.Find(caseId)?.Id ?? caseId.Trim();
        return RecordingSetName.IsCaseId(id)
            ? await RecordingStoreSets.ListAsync(store, System, id, id, cancellationToken)
            : [];
    }

    public Task<Stream> OpenAsync(RecordingSetFile file, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(file);
        return store.OpenAsync(file.Locator, cancellationToken);
    }
}
