using System.Globalization;
using System.IO.Abstractions;

namespace _42.Testing.UI.Automation.Reporting.Repository;

// Publishes a recording into the recording store, once per case of the repository that the test links: the links meant
// for the repository resolve to their cases (by id or alias), and the set goes into the case's folder, named by the
// case's own id: <case id>/case-<id>-<yyyyMMdd>-<commit7>[-<variant>]<suffix> (RecordingStoreSets, below
// Recording:Store:Prefix, which the runtime applies), the files of RecordingSetFiles in its order with the video last.
// The variant is the test's (TestIdentity.Variant), so variants that link one case have a set each, titled "Recording
// <date> <commit> (<variant>)". A set whose video the store has is not written again (AlreadyPublished), and a file of
// the store is never overwritten. A link that finds no case is left out: it belongs to another system.
public sealed class RepositoryRecordingPublisher : ITestRecordingPublisher
{
    private readonly IRecordingStore store;
    private readonly Lazy<RepositoryCaseCatalog> cases;
    private readonly IFileSystem fileSystem;

    public RepositoryRecordingPublisher(IRecordingStore store, Func<RepositoryCaseCatalog> cases, IFileSystem? fileSystem = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(cases);

        this.store = store;
        this.cases = new Lazy<RepositoryCaseCatalog>(cases);
        this.fileSystem = fileSystem ?? new FileSystem();
    }

    public string System => RepositoryProvider.SystemName;

    public async Task<IReadOnlyList<RecordingPublication>> PublishAsync(RecordingSubmission submission, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(submission);

        var catalog = cases.Value;
        var ids = submission.Test.Cases
            .Where(link => link.AppliesTo(System))
            .Select(link => catalog.Find(link.Id)?.Id)
            .OfType<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var variant = submission.Test.Variant is { } name ? $" ({name})" : string.Empty;
        var title = string.Create(CultureInfo.InvariantCulture, $"Recording {submission.RecordedAt:yyyy-MM-dd} {RecordingSetName.ShortCommit(submission.Commit)}{variant}");
        var publications = new List<RecordingPublication>(ids.Count);
        foreach (var id in ids)
        {
            try
            {
                var baseName = RecordingSetName.Create(id, submission.RecordedAt, submission.Commit, submission.Test.Variant);
                var write = await RecordingStoreSets.WriteAsync(store, id, baseName, submission.Files, Open, cancellationToken);
                publications.Add(new RecordingPublication(System, id, title, write.Files, write.AlreadyStored, write.Error));
            }
            catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                publications.Add(new RecordingPublication(System, id, title, [], AlreadyPublished: false, Error: exception.Message));
            }
        }

        return publications;
    }

    // Null for a file that is not there: it is left out of the set.
    private Stream? Open(TestArtifact artifact)
    {
        return fileSystem.File.Exists(artifact.Path) ? fileSystem.File.OpenRead(artifact.Path) : null;
    }
}
