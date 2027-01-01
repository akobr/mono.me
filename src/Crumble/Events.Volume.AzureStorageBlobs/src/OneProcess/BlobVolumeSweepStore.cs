using System.Text.Json;
using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;

namespace _42.Crumble;

/// <summary>
/// Keeps the position of a volume in a small blob of the same account, so that a host of one process needs no other storage.
/// Applications with different names can listen to the same volume.
/// </summary>
internal sealed class BlobVolumeSweepStore(BlobServiceClient account, string applicationName, string volumeKey, TimeProvider clock) : IVolumeSweepStore
{
    public const string ContainerName = "crumble-volume-events";

    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web)
    {
        // a position without one of its parts is a damaged one, and not the year 1
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
    };

    private readonly BlobContainerClient _container = account.GetBlobContainerClient(ContainerName);
    private readonly string _name = $"{applicationName}/{volumeKey}.json";

    public VolumePosition? Position { get; set; }

    /// <summary>Reads the position that an earlier run of the application has written.</summary>
    /// <returns><see langword="false"/> when there is none, so that this is the first start.</returns>
    /// <exception cref="JsonException">The blob is there, but it is no position.</exception>
    public async Task<bool> ReadAsync(CancellationToken stopping)
    {
        using var timeout = new CancellationTokenSource(VolumeSweeper.StorageTimeout, clock);
        using var cut = CancellationTokenSource.CreateLinkedTokenSource(stopping, timeout.Token);
        BinaryData content;

        try
        {
            content = (await _container.GetBlobClient(_name).DownloadContentAsync(cut.Token)).Value.Content;
        }
        catch (RequestFailedException exception) when (exception.ErrorCode == BlobErrorCode.BlobNotFound || exception.ErrorCode == BlobErrorCode.ContainerNotFound)
        {
            return false;
        }

        Position = JsonSerializer.Deserialize<VolumePosition>(content, SerializerOptions) is { Sweep: null or { Prefixes.Length: > 0 } } position
            ? position
            : throw new JsonException($"The blob '{_name}' in the container '{ContainerName}' is no position of a volume.");
        return true;
    }

    /// <remarks>It is one upload, so a reader never sees a part of it. The stop of the host does not cut it: the crumbs have started.</remarks>
    public async Task WriteAsync()
    {
        using var timeout = new CancellationTokenSource(VolumeSweeper.StorageTimeout, clock);
        var content = new BinaryData(JsonSerializer.SerializeToUtf8Bytes(Position, SerializerOptions));

        try
        {
            await UploadAsync(content, timeout.Token);
        }
        catch (RequestFailedException exception) when (exception.ErrorCode == BlobErrorCode.ContainerNotFound)
        {
            await _container.CreateIfNotExistsAsync(cancellationToken: timeout.Token);
            await UploadAsync(content, timeout.Token);
        }
    }

    private Task UploadAsync(BinaryData content, CancellationToken cancellationToken)
    {
        var options = new BlobUploadOptions { HttpHeaders = new BlobHttpHeaders { ContentType = "application/json" } };
        return _container.GetBlobClient(_name).UploadAsync(content, options, cancellationToken);
    }
}
