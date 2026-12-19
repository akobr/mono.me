namespace _42.Testing.UI.Automation;

// Where recordings are kept apart from a test management system: a folder, an Azure Blob container. Paths use '/',
// relative to the store's root (RecordingStorePaths), e.g. SCH-TYP-06/case-SCH-TYP-06-20261219-3a6b6db.webm; the
// runtime puts them under Recording:Store:Prefix. A store has no deletes: it keeps every file, and retention is the
// store's own business (e.g. a lifecycle rule of the container). RecordingStoreSets writes and lists the sets in it.
public interface IRecordingStore
{
    // The kind of Recording:Store:Kind, e.g. Folder or AzureBlob.
    string Kind { get; }

    // The files whose path starts with prefix, e.g. "SCH-TYP-06/" or "SCH-TYP-06/case-", by path; every file for "".
    Task<IReadOnlyList<StoredFile>> ListAsync(string prefix, CancellationToken cancellationToken = default);

    // Throws RecordingStoreConflictException when the path exists: a file is never overwritten.
    Task PutAsync(string path, Stream content, string contentType, CancellationToken cancellationToken = default);

    // The content of a file; the caller disposes it. Throws FileNotFoundException for a path the store does not have.
    Task<Stream> OpenAsync(string path, CancellationToken cancellationToken = default);
}
