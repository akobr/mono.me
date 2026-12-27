using System.Text.Json;
using Azure.Storage;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Microsoft.Extensions.Logging;

namespace _42.Crumble;

/// <summary>
/// Stores the inputs and outputs of runs. It never fails: what happened to a payload is in the record of its run, and that
/// record must not be lost with the payload.
/// </summary>
internal sealed class JournalPayloads(
    TableJournalSettings settings,
    JournalGuard recordGuard,
    ILogger logger,
    BlobServiceClient? blobs,
    TimeProvider? timeProvider)
{
    // Above it, a slow upload says more about the payload than about the storage.
    private const int LargeSize = 1024 * 1024;

    // A small payload is one request, and a large one does not depend on the speed of one connection.
    private static readonly StorageTransferOptions Transfer = new()
    {
        InitialTransferSize = 4 * 1024 * 1024,
        MaximumTransferSize = 4 * 1024 * 1024,
        MaximumConcurrency = 8,
    };

    // each has a pause of its own, so that a large payload that takes too long does not stop the small ones of other crumbs
    private readonly JournalGuard _smallGuard = CreateGuard(recordGuard, timeProvider);
    private readonly JournalGuard _largeGuard = CreateGuard(recordGuard, timeProvider);

    /// <param name="day">The day of the run.</param>
    /// <param name="context">The run.</param>
    /// <param name="part">Either <see cref="JournalStorage.Input"/> or <see cref="JournalStorage.Output"/>.</param>
    /// <param name="value">The input or the output.</param>
    public async Task<CrumbPayload> StoreAsync(DateOnly day, ICrumbInnerExecutionContext context, string part, object? value)
    {
        if (value is null)
        {
            return CrumbPayload.None;
        }

        var type = value.GetType();
        var payload = new CrumbPayload(CrumbPayloadState.NotEnabled, type.ToString());

        if (!settings.IsFullStoreEnabled)
        {
            return payload;
        }

        var json = new PayloadBuffer(settings.MaxPayloadSize);

        // Not under the guard: a value that takes long and then fails says nothing about the storage.
        try
        {
            JsonSerializer.Serialize(json, value, type, settings.SerializerOptions);
        }
        catch (Exception exception)
        {
            // the serializer throws several kinds, and a property of the value can throw any
            logger.LogWarning(
                exception,
                "The {Part} of the crumb {CrumbKey} with Id {Id} is not in the journal, because it cannot become JSON",
                part,
                context.CrumbKey,
                context.ExecutionContext.Id);
            return payload with { State = CrumbPayloadState.NotSerializable };
        }

        payload = payload with { Size = json.Size };

        if (json.IsTooLarge)
        {
            return payload with { State = CrumbPayloadState.TooLarge };
        }

        try
        {
            await UploadAsync(JournalStorage.GetBlobName(day, context.ExecutionContext.Id, part), json);
            return payload with { State = CrumbPayloadState.Stored };
        }
        catch (Exception exception)
        {
            logger.LogError(
                exception,
                "The journal failed to store the {Part} of the crumb {CrumbKey} with Id {Id}, which has {Size} bytes",
                part,
                context.CrumbKey,
                context.ExecutionContext.Id,
                json.Size);
            return payload with { State = CrumbPayloadState.Failed };
        }
    }

    /// <summary>The record of the run has the other half of the time.</summary>
    private static JournalGuard CreateGuard(JournalGuard recordGuard, TimeProvider? timeProvider) => new(timeProvider)
    {
        Timeout = recordGuard.Timeout == Timeout.InfiniteTimeSpan ? Timeout.InfiniteTimeSpan : recordGuard.Timeout / 2,
        Pause = recordGuard.Pause,
    };

    private async Task UploadAsync(string blobName, PayloadBuffer json)
    {
        var account = blobs ?? throw new InvalidOperationException(JournalStorage.MissingBlobClient);
        var blob = account.GetBlobContainerClient(JournalStorage.ContainerName).GetBlobClient(blobName);

        // Without a condition: with the one for a new blob, the SDK fails when it repeats a request whose answer was lost.
        var options = new BlobUploadOptions
        {
            HttpHeaders = new BlobHttpHeaders { ContentType = "application/json" },
            TransferOptions = Transfer,
        };

        var guard = json.Size > LargeSize ? _largeGuard : _smallGuard;
        using var givenUp = new CancellationTokenSource();

        try
        {
            // a late failure is only the one of the cancellation below
            await guard.RecordAsync(() => blob.UploadAsync(json.Content, options, givenUp.Token), static _ => { });
        }
        finally
        {
            // The SDK would try for minutes, keep the JSON in the memory, and could store it after the record says it failed.
            await givenUp.CancelAsync();
        }
    }
}
