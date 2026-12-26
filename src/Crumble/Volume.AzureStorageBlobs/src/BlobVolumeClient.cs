using System.Runtime.CompilerServices;
using System.Text.Json;
using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;

namespace _42.Crumble;

/// <summary>The entities of a volume are the blobs of a container. The client does not create the container.</summary>
internal sealed class BlobVolumeClient(BlobContainerClient container, VolumePaths paths, JsonSerializerOptions serializerOptions) : IVolumeClient
{
    public async Task<Stream?> GetContent(string path, CancellationToken cancellationToken = default)
    {
        var blob = GetBlob(path);

        try
        {
            var content = await blob.OpenReadAsync(cancellationToken: cancellationToken);

            if (content.Length > 0)
            {
                return content;
            }

            var properties = await blob.GetPropertiesAsync(cancellationToken: cancellationToken);
            return BlobStorage.IsFolder(properties.Value.Metadata) ? null : content;
        }
        catch (RequestFailedException exception) when (exception.ErrorCode == BlobErrorCode.BlobNotFound)
        {
            return null;
        }
    }

    public async Task WriteContent(string path, Stream content, CancellationToken cancellationToken = default)
    {
        await GetBlob(path).UploadAsync(content, overwrite: true, cancellationToken);
    }

    public async Task<TModel?> GetModel<TModel>(string path, CancellationToken cancellationToken = default)
    {
        BlobDownloadStreamingResult download;

        try
        {
            download = await GetBlob(path).DownloadStreamingAsync(cancellationToken: cancellationToken);
        }
        catch (RequestFailedException exception) when (exception.ErrorCode == BlobErrorCode.BlobNotFound)
        {
            return default;
        }

        using (download)
        {
            if (BlobStorage.IsFolder(download.Details.Metadata))
            {
                return default;
            }

            return await JsonSerializer.DeserializeAsync<TModel>(download.Content, serializerOptions, cancellationToken)
                ?? throw new JsonException($"The entity '{path}' has the JSON value null, which is not a model.");
        }
    }

    public async Task WriteModel<TModel>(string path, TModel model, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(model);

        // in memory first: a model that cannot be serialised must not leave half of itself in the storage
        var content = new BinaryData(JsonSerializer.SerializeToUtf8Bytes(model, serializerOptions));
        var options = new BlobUploadOptions { HttpHeaders = new BlobHttpHeaders { ContentType = "application/json" } };
        await GetBlob(path).UploadAsync(content, options, cancellationToken);
    }

    public IAsyncEnumerable<string> GetItems(string path, CancellationToken cancellationToken = default)
    {
        return ListPathsAsync(paths.GetPrefix(path), cancellationToken);
    }

    private async IAsyncEnumerable<string> ListPathsAsync(string prefix, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await foreach (var blob in container.GetBlobsAsync(BlobTraits.Metadata, BlobStates.None, prefix, cancellationToken))
        {
            // an account with a hierarchical namespace takes "//" for "/", so it also gives names that start with another text
            if (BlobStorage.IsFolder(blob.Metadata) || !blob.Name.StartsWith(prefix, StringComparison.Ordinal))
            {
                continue;
            }

            var path = paths.GetPath(blob.Name);

            // some tools create a blob for a folder, whose name ends with a slash: the one of the client's folder has no path
            if (path.Length > 0)
            {
                yield return path;
            }
        }
    }

    /// <summary>The SDK changes some names, and would open another blob then.</summary>
    private BlobClient GetBlob(string path)
    {
        var name = paths.GetName(path);
        var blob = container.GetBlobClient(name);

        return blob.Name == name
            ? blob
            : throw new ArgumentException(
                $"The Azure SDK would open the blob '{blob.Name}' for the path '{path}'. Leave out the '/' when you mean this blob. For a name that has a '/' at one of its ends, set {nameof(BlobClientOptions.TrimBlobNameSlashes)} to false in the options of the {nameof(BlobServiceClient)}.",
                nameof(path));
    }
}
