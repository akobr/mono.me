using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using _42.Platform.Storyteller.Entities.ChangeEvents;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Newtonsoft.Json;

namespace _42.Platform.Storyteller.ChangeEvents;

// Builds the change records of the writes and adds them to their batches. Off (ChangeEvents:Enabled false, the default)
// it builds none and adds nothing, so a deployment without change events writes exactly what it wrote before. A record
// is always the last operation of its batch, so the indexes of the batch's other results stay as they were.
public sealed class ChangeRecorder
{
    // Room for the system properties Cosmos adds to the stored item (_rid, _self, _etag, _attachments, _ts).
    private const int SystemPropertiesAllowance = 200;

    private static readonly JsonSerializerSettings SizeSettings = new() { NullValueHandling = NullValueHandling.Ignore };

    private readonly ChangeEventsOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<ChangeRecorder> _logger;

    public ChangeRecorder(IOptions<ChangeEventsOptions> options, TimeProvider? timeProvider = null, ILogger<ChangeRecorder>? logger = null)
    {
        _options = options.Value;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _logger = logger ?? NullLogger<ChangeRecorder>.Instance;
    }

    public bool IsEnabled => _options.Enabled;

    public int TimeToLiveInSeconds => (int)Math.Clamp(
        _options.RecordRetention.TotalSeconds,
        TimeSpan.FromHours(ChangeEventsOptions.MinRecordRetentionHours).TotalSeconds,
        TimeSpan.FromHours(ChangeEventsOptions.MaxRecordRetentionHours).TotalSeconds);

    // The record of the entries in the partition of their change; null when change events are off or there is nothing
    // to record. The organization and the partition key must be the batch's.
    public ChangeRecordEntity? Create(
        string organization,
        string partitionKey,
        string project,
        string view,
        IReadOnlyList<ChangeEntry> entries,
        ChangeActor? actor = null,
        ChangeOrigin? origin = null)
    {
        ArgumentNullException.ThrowIfNull(entries);

        if (!IsEnabled || entries.Count == 0)
        {
            return null;
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(organization);
        ArgumentException.ThrowIfNullOrWhiteSpace(partitionKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(project);
        ArgumentException.ThrowIfNullOrWhiteSpace(view);

        var now = _timeProvider.GetUtcNow();
        var record = new ChangeRecord
        {
            Id = ChangeRecordIds.New(now),
            Organization = organization,
            PartitionKey = partitionKey,
            Project = project,
            View = view,
            Time = now,
            Actor = actor,
            Origin = origin,
            Changes = entries,
        };

        return ChangeRecordEntity.FromRecord(record, partitionKey, TimeToLiveInSeconds);
    }

    // Adds the record as the next operation of the batch; nothing without one.
    public void Add(TransactionalBatch batch, ChangeRecordEntity? record)
    {
        ArgumentNullException.ThrowIfNull(batch);

        if (record is not null)
        {
            batch.CreateItem(record);
        }
    }

    // A record on its own, after a change that could not take it into its batch. Throws what Cosmos DB throws.
    public async Task WriteAsync(OrganizationContainer repository, ChangeRecordEntity record, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(record);

        await repository.Container.CreateItemAsync(
            record,
            repository.Key(record.PartitionKey),
            new ItemRequestOptions { EnableContentResponseOnWrite = false },
            cancellationToken);
    }

    // A record on its own after its change committed without it (a batch above the request limit only because of the
    // record). Best effort: the change is written already, so a failure is logged and loses only the change's events.
    public async Task<bool> TryWriteAsync(OrganizationContainer repository, ChangeRecordEntity record, CancellationToken cancellationToken = default)
    {
        try
        {
            await WriteAsync(repository, record, cancellationToken);
            return true;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _logger.LogWarning(
                exception,
                "The change record {RecordId} of {Organization}/{PartitionKey} was not written after its change; the change sends no events.",
                record.Id,
                record.Organization,
                record.PartitionKey);
            return false;
        }
    }

    // The size of the record in a batch, for the payload limit of the batch.
    public long EstimateBytes(ChangeRecordEntity record)
    {
        ArgumentNullException.ThrowIfNull(record);
        return Encoding.UTF8.GetByteCount(JsonConvert.SerializeObject(record, SizeSettings)) + SystemPropertiesAllowance;
    }

    // The size of a record of the partition without its entries; with EstimateEntryBytes of each entry it is about
    // EstimateBytes of the whole record. For packing entries into batches before their records exist.
    public long EstimateEnvelopeBytes(
        string organization,
        string partitionKey,
        string project,
        string view,
        ChangeActor? actor = null,
        ChangeOrigin? origin = null)
    {
        var now = _timeProvider.GetUtcNow();
        var envelope = new ChangeRecord
        {
            Id = ChangeRecordIds.New(now),
            Organization = organization,
            PartitionKey = partitionKey,
            Project = project,
            View = view,
            Time = now,
            Actor = actor,
            Origin = origin,
            Changes = [],
        };

        return EstimateBytes(ChangeRecordEntity.FromRecord(envelope, partitionKey, TimeToLiveInSeconds));
    }

    // The size an entry adds to a record, with its separating comma.
    public long EstimateEntryBytes(ChangeEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return Encoding.UTF8.GetByteCount(JsonConvert.SerializeObject(entry, SizeSettings)) + 1;
    }
}
