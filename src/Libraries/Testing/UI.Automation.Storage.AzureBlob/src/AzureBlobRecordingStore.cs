using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;

namespace _42.Testing.UI.Automation.Storage.AzureBlob;

// A recording store in an Azure Blob container (Recording:Store:Kind AzureBlob): a path of the store is the name of a
// block blob in the container. A blob is put with If-None-Match: *, so one that exists is a conflict (409
// BlobAlreadyExists or 412 ConditionNotMet becomes RecordingStoreConflictException; another 409 or 412 stays a failure),
// never an overwrite; a put that fails leaves no blob, because a block blob is
// committed whole. The container must exist: the store never creates it, and a missing container is an
// InvalidOperationException that names it. A listing leaves out the names that are not paths of a store
// (RecordingStorePaths) and the folders of an account with a hierarchical namespace.
public sealed class AzureBlobRecordingStore : IRecordingStore
{
    public const string StoreKind = "AzureBlob";

    // The metadata that marks a folder in an account with a hierarchical namespace (Data Lake Storage).
    private const string FolderMetadata = "hdi_isfolder";

    private readonly BlobContainerClient container;

    public AzureBlobRecordingStore(BlobContainerClient container)
    {
        ArgumentNullException.ThrowIfNull(container);

        this.container = container;
        Location = WithoutQuery(container.Uri);
    }

    public string Kind => StoreKind;

    // The container's URL without its query, which may hold a SAS, so it can be shown.
    public string Location { get; }

    public async Task<IReadOnlyList<StoredFile>> ListAsync(string prefix, CancellationToken cancellationToken = default)
    {
        RecordingStorePaths.CheckPrefix(prefix, nameof(prefix));

        var files = new List<StoredFile>();
        var options = new GetBlobsOptions { Traits = BlobTraits.Metadata, Prefix = prefix.Length == 0 ? null : prefix };
        try
        {
            await foreach (var blob in container.GetBlobsAsync(options, cancellationToken))
            {
                if (!RecordingStorePaths.IsPath(blob.Name) || IsFolder(blob))
                {
                    continue;
                }

                files.Add(new StoredFile(blob.Name, blob.Properties.ContentLength ?? 0, blob.Properties.LastModified ?? default));
            }
        }
        catch (RequestFailedException exception) when (IsMissingContainer(exception))
        {
            throw MissingContainer(exception);
        }

        return [.. files.OrderBy(file => file.Path, StringComparer.Ordinal)];
    }

    public async Task PutAsync(string path, Stream content, string contentType, CancellationToken cancellationToken = default)
    {
        RecordingStorePaths.CheckPath(path, nameof(path));
        ArgumentNullException.ThrowIfNull(content);

        var options = new BlobUploadOptions
        {
            HttpHeaders = string.IsNullOrWhiteSpace(contentType) ? null : new BlobHttpHeaders { ContentType = contentType },

            // If-None-Match: *, the put of a blob that does not exist yet.
            Conditions = new BlobRequestConditions { IfNoneMatch = ETag.All },
        };

        try
        {
            await container.GetBlobClient(path).UploadAsync(content, options, cancellationToken);
        }
        catch (RequestFailedException exception) when (IsMissingContainer(exception))
        {
            throw MissingContainer(exception);
        }
        catch (RequestFailedException exception) when (IsConflict(exception))
        {
            throw new RecordingStoreConflictException(path, exception);
        }
    }

    public async Task<Stream> OpenAsync(string path, CancellationToken cancellationToken = default)
    {
        RecordingStorePaths.CheckPath(path, nameof(path));

        try
        {
            var download = await container.GetBlobClient(path).DownloadStreamingAsync(new BlobDownloadOptions(), cancellationToken);
            return download.Value.Content;
        }
        catch (RequestFailedException exception) when (IsMissingContainer(exception))
        {
            throw MissingContainer(exception);
        }
        catch (RequestFailedException exception) when (exception.Status == 404)
        {
            throw new FileNotFoundException($"The recording store has no {path}.", path, exception);
        }
    }

    private static bool IsFolder(BlobItem blob)
    {
        return blob.Metadata is { } metadata
            && metadata.TryGetValue(FolderMetadata, out var value)
            && string.Equals(value, "true", StringComparison.OrdinalIgnoreCase);
    }

    // The answers of If-None-Match: * for a blob that exists: 409 BlobAlreadyExists for a put of the blob, 412
    // ConditionNotMet for the commit of its blocks. Any other 409 or 412, such as ContainerBeingDeleted or
    // ContainerDisabled, is a failure: nothing was stored.
    private static bool IsConflict(RequestFailedException exception)
    {
        return (exception.Status == 409 && string.Equals(exception.ErrorCode, BlobErrorCode.BlobAlreadyExists.ToString(), StringComparison.Ordinal))
            || (exception.Status == 412 && string.Equals(exception.ErrorCode, BlobErrorCode.ConditionNotMet.ToString(), StringComparison.Ordinal));
    }

    private static bool IsMissingContainer(RequestFailedException exception)
    {
        return exception.Status == 404 && string.Equals(exception.ErrorCode, BlobErrorCode.ContainerNotFound.ToString(), StringComparison.Ordinal);
    }

    private static string WithoutQuery(Uri uri)
    {
        return uri.GetComponents(UriComponents.SchemeAndServer | UriComponents.Path, UriFormat.UriEscaped);
    }

    private InvalidOperationException MissingContainer(RequestFailedException exception)
    {
        return new InvalidOperationException($"The container {Location} of the recording store does not exist; the store does not create it.", exception);
    }
}
