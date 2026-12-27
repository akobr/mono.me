using Azure;
using Azure.Data.Tables;
using Azure.Data.Tables.Models;
using Azure.Storage.Blobs;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace _42.Crumble;

/// <summary>
/// Records each run in a row of an Azure table, and with <see cref="TableJournalSettings.IsFullStoreEnabled"/> its input and
/// output in blobs. <see cref="TablesJournalReader"/> reads them.
/// </summary>
public class TablesJournalClient(
    TableServiceClient tables,
    IOptions<TableJournalSettings> settings,
    JournalGuard guard,
    ILogger<TablesJournalClient> logger,
    BlobServiceClient? blobs = null,
    TimeProvider? timeProvider = null) : IJournalClient
{
    private readonly TableClient _runs = tables.GetTableClient(JournalStorage.TableName);
    private readonly JournalPayloads _payloads = new(settings.Value, guard, logger, blobs, timeProvider);

    public async Task EnrollBeginningOfCrumb(ICrumbInnerExecutionContext context)
    {
        var execution = context.ExecutionContext;
        var day = JournalStorage.GetDay(execution.Id, context.StartTime);

        // before its record, so that a record that says it is stored is right
        var input = await _payloads.StoreAsync(day, context, JournalStorage.Input, context.Input);

        var record = new CrumbRecordEntity(
            day,
            execution.Id,
            context.CrumbKey,
            execution.ContextKey,
            GetProperty(VolumeKeys.PropertyName),
            GetProperty(EventKeys.TypePropertyName),
            GetProperty(EventKeys.IdPropertyName),
            CrumbState.Executing,
            context.StartTime,
            TimeSpan.Zero,
            input,
            CrumbPayload.None);

        try
        {
            using var response = await _runs.AddEntityAsync(record.ToTableEntity());
        }
        catch (RequestFailedException exception) when (exception.ErrorCode == TableErrorCode.EntityAlreadyExists)
        {
            // The id belongs to this run alone, so the row is from an earlier try of the SDK whose answer was lost.
        }

        string? GetProperty(string name) => execution.Properties.TryGetValue(name, out var value) ? value as string : null;
    }

    public async Task EnrollEndOfCrumb(ICrumbInnerExecutionContext context)
    {
        var duration = DateTimeOffset.UtcNow - context.StartTime; // before the output takes its time
        var id = context.ExecutionContext.Id;
        var day = JournalStorage.GetDay(id, context.StartTime);
        var isCompleted = context.Exception is null;

        // after a failure, an output is one of an earlier attempt, or one that a middleware refused
        var output = await _payloads.StoreAsync(day, context, JournalStorage.Output, isCompleted ? context.Output : null);

        var end = CrumbRecordEntity.ToEndEntity(day, id, isCompleted ? CrumbState.Completed : CrumbState.Failed, duration, output);

        // not an upsert: it would create half of a row when somebody has deleted the row in the meantime
        using var response = await _runs.UpdateEntityAsync(end, ETag.All, TableUpdateMode.Merge);
    }
}
