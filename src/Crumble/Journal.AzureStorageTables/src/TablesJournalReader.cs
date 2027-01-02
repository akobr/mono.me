using System.Runtime.CompilerServices;
using System.Text.Json;
using Azure;
using Azure.Data.Tables;
using Azure.Storage.Blobs.Models;
using Microsoft.Extensions.Options;

namespace _42.Crumble;

/// <summary>Reads the runs that <see cref="TablesJournalClient"/> has recorded.</summary>
public class TablesJournalReader(
    TableServiceClient tables,
    IOptions<TableJournalSettings> settings,
    IServiceProvider services)
{
    private readonly TableClient _runs = tables.GetTableClient(JournalStorage.TableName);
    private readonly JsonSerializerOptions _options = CompleteJson.CreateReadOptions(settings.Value.SerializerOptions);

    /// <summary>Finds a run by the id that <see cref="IFlowClient"/> returned for it, or that the log has for a failure.</summary>
    /// <param name="executionId">The id of the execution, a GUID of version 7.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>
    /// The run, or <see langword="null"/> when there is no record of it: it has not started yet, its beginning could not be
    /// recorded, or the id is wrong.
    /// </returns>
    /// <exception cref="ArgumentException">The id is not of version 7, so it does not say on which day the run is recorded.</exception>
    public async Task<CrumbRecordEntity?> FindRunAsync(Guid executionId, CancellationToken cancellationToken = default)
    {
        if (!JournalStorage.TryGetDay(executionId, out var day))
        {
            throw new ArgumentException($"The id {executionId} is not a GUID of version 7, as the ids of runs are.", nameof(executionId));
        }

        var row = await _runs.GetEntityIfExistsAsync<TableEntity>(
            JournalStorage.GetPartitionKey(day),
            JournalStorage.GetRowKey(executionId),
            cancellationToken: cancellationToken);

        return row.HasValue ? CrumbRecordEntity.FromTableEntity(row.Value!) : null;
    }

    /// <summary>Gets the runs whose ids were made on a day in UTC, the oldest first.</summary>
    /// <param name="day">The day.</param>
    /// <param name="crumbKey">The key of a crumb, or <see langword="null"/> for the runs of all.</param>
    /// <param name="cancellationToken">Cancels the requests.</param>
    public async IAsyncEnumerable<CrumbRecordEntity> GetRunsAsync(
        DateOnly day,
        string? crumbKey = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var partitionKey = JournalStorage.GetPartitionKey(day);
        var filter = crumbKey is null
            ? TableClient.CreateQueryFilter($"PartitionKey eq {partitionKey}")
            : TableClient.CreateQueryFilter($"PartitionKey eq {partitionKey} and CrumbKey eq {crumbKey}");

        await foreach (var row in _runs.QueryAsync<TableEntity>(filter, cancellationToken: cancellationToken))
        {
            yield return CrumbRecordEntity.FromTableEntity(row);
        }
    }

    /// <summary>Reads the input of a run, for example to start the crumb again with it.</summary>
    /// <typeparam name="TInput">
    /// The type that the input had, see <see cref="CrumbPayload.Type"/>. For a derived class it is not the type that the crumb
    /// declares, which would come back without an error when the class adds nothing. Or <see cref="JsonElement"/> for the
    /// JSON as it is.
    /// </typeparam>
    /// <returns>The input. The default of the type when the crumb has none, or when it was <see langword="null"/>.</returns>
    /// <exception cref="InvalidOperationException">
    /// The journal does not have the input, it cannot be read as <typeparamref name="TInput"/>, or a part of it would be lost
    /// or different.
    /// </exception>
    public Task<TInput?> ReadInputAsync<TInput>(CrumbRecordEntity run, CancellationToken cancellationToken = default)
    {
        return ReadAsync<TInput>(run, JournalStorage.Input, run.Input, cancellationToken);
    }

    /// <summary>Reads the output of a run that has completed.</summary>
    /// <typeparam name="TOutput">
    /// The type that the output had, see <see cref="CrumbPayload.Type"/>. For a derived class it is not the type that the crumb
    /// declares, which would come back without an error when the class adds nothing. Or <see cref="JsonElement"/> for the
    /// JSON as it is.
    /// </typeparam>
    /// <returns>The output. The default of the type when the crumb has none, or when it was <see langword="null"/>.</returns>
    /// <exception cref="InvalidOperationException">
    /// The run has not completed, the journal does not have the output, it cannot be read as <typeparamref name="TOutput"/>,
    /// or a part of it would be lost or different.
    /// </exception>
    public async Task<TOutput?> ReadOutputAsync<TOutput>(CrumbRecordEntity run, CancellationToken cancellationToken = default)
    {
        return run.State == CrumbState.Completed
            ? await ReadAsync<TOutput>(run, JournalStorage.Output, run.Output, cancellationToken)
            : throw new InvalidOperationException($"The run {run.CrumbId} has no output: its state is {run.State}.");
    }

    private async Task<TValue?> ReadAsync<TValue>(CrumbRecordEntity run, string part, CrumbPayload payload, CancellationToken cancellationToken)
    {
        if (payload.State == CrumbPayloadState.None)
        {
            return default;
        }

        if (payload.State != CrumbPayloadState.Stored)
        {
            throw new InvalidOperationException($"The journal does not have the {part} of the run {run.CrumbId}: its state is {payload.State}.");
        }

        var json = await DownloadAsync(run, part, cancellationToken);
        using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = _options.MaxDepth });

        if ((Nullable.GetUnderlyingType(typeof(TValue)) ?? typeof(TValue)) == typeof(JsonElement))
        {
            return (TValue)(object)document.RootElement.Clone();
        }

        try
        {
            // The serializer leaves out what it cannot set, such as a property with a private setter, and says nothing.
            if (document.RootElement.Deserialize<TValue>(_options) is { } value && CompleteJson.IsComplete(document.RootElement, value, _options))
            {
                return value;
            }
        }
        catch (Exception exception)
        {
            // a constructor or a property of the type can throw any
            throw CreateFailure("cannot be read as", exception);
        }

        throw CreateFailure("would have a lost or different part as");

        InvalidOperationException CreateFailure(string problem, Exception? cause = null) => new(
            $"The {part} of the run {run.CrumbId} is a {payload.Type}, and {problem} a {typeof(TValue)}. Read it as a {nameof(JsonElement)} to see all of it.",
            cause);
    }

    private async Task<BinaryData> DownloadAsync(CrumbRecordEntity run, string part, CancellationToken cancellationToken)
    {
        var blob = JournalStorage
            .GetContainer(services)
            .GetBlobClient(JournalStorage.GetBlobName(run.Date, run.CrumbId, part));

        try
        {
            var download = await blob.DownloadContentAsync(cancellationToken);
            return download.Value.Content;
        }
        catch (RequestFailedException exception)
            when (exception.ErrorCode == BlobErrorCode.BlobNotFound || exception.ErrorCode == BlobErrorCode.ContainerNotFound)
        {
            throw new InvalidOperationException($"The {part} of the run {run.CrumbId} was in the journal, and has been deleted since.", exception);
        }
    }
}
