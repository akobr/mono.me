using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using _42.Platform.Storyteller.Entities.ChangeEvents;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace _42.Platform.Storyteller.ChangeEvents;

// The change event log of each view in the container events (spec 424-49, section 5), partition
// {project}.events.{view} of its organization: a head (evh) with the last sequence given out, and one segment per change
// record (evs.{record guid}) with the record's events. An append creates its segments and moves the head in one
// transactional batch conditioned on the head's ETag, so concurrent appends are serialized by the head and the numbers
// are visible without gaps; a record appended before keeps its numbers. The segments expire after
// ChangeEventsOptions.EventRetentionHours, the head never does.
public sealed class CosmosChangeEventLog : IChangeEventLog
{
    // The largest page a read takes.
    public const int MaxReadLimit = 1_000;

    // Cosmos DB's 100 operations of a transactional batch: the segments and the head.
    internal const int MaxSegmentsPerBatch = 99;

    // Below the 2 MB of a batch request, with room for the head.
    internal const long MaxBatchPayloadBytes = 1_500_000;

    // How often one append renumbers after a concurrent append moved the head (412) or wrote one of its segments (409).
    internal const int MaxConflicts = 32;

    // Segments of a query page: a segment holds up to about a hundred events, so a page stays far below 4 MB.
    internal const int MaxQueryPageSize = 25;

    // The segments of a read's first query page: most reads find one or two new records, and a segment of an
    // invalidation holds up to 99 events, so a larger first page would load many events nobody asked for.
    internal const int FirstQueryPageSize = 4;

    // Room for the system properties Cosmos adds to a stored item (_rid, _self, _etag, _attachments, _ts).
    private const int SystemPropertiesAllowance = 200;

    // The head and its envelope in a batch.
    private const int HeadAllowance = 1_000;

    // Cosmos DB answers a point operation in a container (or a database) that does not exist with 404 and this
    // substatus; a query or a ReadMany reads the container first and answers any 404 for it.
    private const int OwnerResourceNotFound = 1003;

    // A 404 of a read whose session the replica has not reached yet: transient, the container exists.
    private const int ReadSessionNotAvailable = 1002;

    private const string SubStatusHeader = "x-ms-substatus";

    private static readonly JsonSerializerSettings SizeSettings = new() { NullValueHandling = NullValueHandling.Ignore };

    private readonly IContainerRepositoryProvider _repositories;
    private readonly ChangeEventsOptions _options;
    private readonly ChangeEventMapper _mapper;
    private readonly ILogger<CosmosChangeEventLog> _logger;
    private long _loadedSegments;

    public CosmosChangeEventLog(
        IContainerRepositoryProvider repositories,
        IOptions<ChangeEventsOptions> options,
        ChangeEventMapper? mapper = null,
        ILogger<CosmosChangeEventLog>? logger = null)
    {
        _repositories = repositories;
        _options = options.Value;
        _mapper = mapper ?? new ChangeEventMapper();
        _logger = logger ?? NullLogger<CosmosChangeEventLog>.Instance;
    }

    public int TimeToLiveInSeconds => (int)Math.Clamp(
        _options.EventRetention.TotalSeconds,
        TimeSpan.FromHours(ChangeEventsOptions.MinEventRetentionHours).TotalSeconds,
        TimeSpan.FromHours(ChangeEventsOptions.MaxEventRetentionHours).TotalSeconds);

    // The segments the reads of this log loaded from Cosmos DB, for the tests of the read's cost.
    internal long LoadedSegments => Interlocked.Read(ref _loadedSegments);

    public async Task<ChangeEventAppendResult> AppendAsync(
        string organization,
        string project,
        string view,
        IReadOnlyList<ChangeRecord> records,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(records);

        var log = Open(organization, project, view);
        var drafts = CreateDrafts(log, records);

        if (drafts.Count == 0)
        {
            var current = await GetHeadAsync(organization, project, view, cancellationToken: cancellationToken);
            return new ChangeEventAppendResult { Ranges = [], Head = current.LastSequence, AppendedRecords = 0 };
        }

        var ranges = new Dictionary<string, ChangeEventRange>(StringComparer.Ordinal);
        var pending = drafts.ToList();
        var appended = 0;
        var conflicts = 0;

        // 1. the records appended before (a retry, a record read twice from the change feed) keep their numbers
        await TakeAppendedAsync(log, pending, ranges, cancellationToken);
        var head = pending.Count > 0 ? (await ReadHeadAsync(log, null, cancellationToken)).Head : null;

        while (pending.Count > 0)
        {
            // 2. the others, in their order, after the head, with the head moved in the same batch
            var segments = Pack(log, pending, (head?.Entity.LastSequence ?? 0) + 1);
            var nextHead = new ChangeEventHeadEntity
            {
                Organization = log.Repository.Organization,
                PartitionKey = log.PartitionKey,
                Project = log.Project,
                View = log.View,
                LastSequence = segments[^1].LastSequence,
            };

            var batch = log.Repository.Container.CreateTransactionalBatch(log.Key);

            foreach (var segment in segments)
            {
                batch.CreateItem(segment, new TransactionalBatchItemRequestOptions { EnableContentResponseOnWrite = false });
            }

            if (head is null)
            {
                batch.CreateItem(nextHead, new TransactionalBatchItemRequestOptions { EnableContentResponseOnWrite = false });
            }
            else
            {
                batch.ReplaceItem(
                    ChangeEventHeadEntity.HeadId,
                    nextHead,
                    new TransactionalBatchItemRequestOptions { IfMatchEtag = head.ETag, EnableContentResponseOnWrite = false });
            }

            using var response = await batch.ExecuteAsync(cancellationToken);

            if (response.IsSuccessStatusCode)
            {
                foreach (var segment in segments)
                {
                    ranges[segment.Id] = new ChangeEventRange(segment.RecordId, segment.FirstSequence, segment.LastSequence);
                }

                pending.RemoveRange(0, segments.Count);
                appended += segments.Count;
                head = new HeadState(nextHead, response[segments.Count].ETag);
                continue;
            }

            // 3. the failing operation is the one that does not answer 424 (failed because another one failed)
            var (index, status) = FindFailure(response);

            if (status is not (HttpStatusCode.Conflict or HttpStatusCode.PreconditionFailed or HttpStatusCode.NotFound))
            {
                throw new CosmosException(
                    $"The change events of {log} could not be appended: {status} {response.ErrorMessage}",
                    status,
                    0,
                    response.ActivityId,
                    response.RequestCharge);
            }

            if (++conflicts > MaxConflicts)
            {
                throw new CosmosException(
                    $"The change events of {log} could not be appended: {MaxConflicts} concurrent appends moved the head first.",
                    HttpStatusCode.Conflict,
                    0,
                    response.ActivityId,
                    response.RequestCharge);
            }

            _logger.LogDebug(
                "The append of {Count} change event segments to {Log} met a concurrent append ({Status} on operation {Index}), try {Conflicts}.",
                segments.Count,
                log,
                status,
                index,
                conflicts);

            // a segment that exists (409): another append wrote it with its numbers, which stay; it may have written
            // more of these records, so all of them are looked for
            if (index < segments.Count)
            {
                await TakeAppendedAsync(log, pending, ranges, cancellationToken);
            }

            // whoever won moved the head: number the rest after it, after a pause that spreads the appenders apart
            await Task.Delay(TimeSpan.FromMilliseconds(Random.Shared.Next(5, 20 + (10 * Math.Min(conflicts, 10)))), cancellationToken);
            head = (await ReadHeadAsync(log, null, cancellationToken)).Head;
        }

        var ordered = drafts.Select(draft => ranges[draft.SegmentId]).ToList();
        var known = Math.Max(head?.Entity.LastSequence ?? 0, ordered.Max(range => range.LastSequence));
        return new ChangeEventAppendResult { Ranges = ordered, Head = known, AppendedRecords = appended };
    }

    public async Task<ChangeEventHead> GetHeadAsync(
        string organization,
        string project,
        string view,
        string? consistencyToken = null,
        CancellationToken cancellationToken = default)
    {
        var (head, sessionToken) = await ReadHeadAsync(Open(organization, project, view), consistencyToken, cancellationToken);
        return new ChangeEventHead(head?.Entity.LastSequence ?? 0, sessionToken ?? consistencyToken);
    }

    public Task<ChangeEventLogPage> ReadAsync(
        string organization,
        string project,
        string view,
        long after,
        int limit,
        string? consistencyToken = null,
        CancellationToken cancellationToken = default)
    {
        return ReadRangeAsync(organization, project, view, after, long.MaxValue, limit, consistencyToken, cancellationToken);
    }

    public async Task<ChangeEventLogPage> ReadRangeAsync(
        string organization,
        string project,
        string view,
        long after,
        long through,
        int limit,
        string? consistencyToken = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(after);
        ArgumentOutOfRangeException.ThrowIfLessThan(through, after);
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(limit, MaxReadLimit);

        var log = Open(organization, project, view);

        if (through == after)
        {
            return new ChangeEventLogPage { Events = [], LastSequence = after, ConsistencyToken = consistencyToken };
        }

        var read = await QuerySegmentsAsync(log, after, through, limit, consistencyToken, cancellationToken);
        var token = read.SessionToken ?? consistencyToken;
        long? head = null;

        if (read.Segments.Count == 0)
        {
            // nothing new, or everything after 'after' is gone: the head tells them apart
            var (headState, headToken) = await ReadHeadAsync(log, consistencyToken, cancellationToken);
            head = headState?.Entity.LastSequence ?? 0;
            token = headToken ?? token;

            if (head <= after)
            {
                return new ChangeEventLogPage { Events = [], LastSequence = after, Head = head, ConsistencyToken = token };
            }

            // the head is above 'after': query again in the head read's session, which sees at least what that read saw,
            // so a segment committed after the first query is not taken for a gap
            read = await QuerySegmentsAsync(log, after, through, limit, headToken ?? consistencyToken, cancellationToken);
            token = read.SessionToken ?? token;

            if (read.Segments.Count == 0)
            {
                // the event after 'after' was written (the head is above it) and is gone; the oldest one the log still
                // holds may lie above through
                var above = through == long.MaxValue
                    ? []
                    : (await QuerySegmentsAsync(log, after, long.MaxValue, 1, headToken ?? consistencyToken, cancellationToken)).Segments;
                return Expired(after, above.Count > 0 ? above[0].FirstSequence : head.Value + 1, head, token);
            }
        }

        var first = read.Segments[0];

        if (first.FirstSequence > after + 1)
        {
            return Expired(after, first.FirstSequence, head, token);
        }

        var events = new List<ChangeCloudEvent>(Math.Min(limit, 128));
        var next = after + 1;

        foreach (var segment in read.Segments)
        {
            // segments are numbered without gaps; one that does not follow ends the page, and the next read starting
            // there finds the gap as expired history
            if (segment.FirstSequence > next || events.Count >= limit)
            {
                break;
            }

            var last = Math.Min(Math.Min(segment.LastSequence, segment.FirstSequence + segment.Events.Count - 1), through);

            for (var sequence = Math.Max(next, segment.FirstSequence); sequence <= last && events.Count < limit; sequence++)
            {
                var stored = segment.Events[(int)(sequence - segment.FirstSequence)];
                events.Add(stored with { Sequence = ChangeEventSequence.Format(sequence) });
                next = sequence + 1;
            }
        }

        return new ChangeEventLogPage
        {
            Events = events,
            LastSequence = next - 1,
            IsFull = events.Count >= limit,
            Head = head,
            ConsistencyToken = token,
        };
    }

    // The size of the next query page: the segments that likely hold the events still missing, by the events per
    // segment seen so far, from one to MaxQueryPageSize.
    internal static int NextQueryPageSize(long missingEvents, long eventsSoFar, int segmentsSoFar)
    {
        if (missingEvents <= 0)
        {
            return 1;
        }

        if (segmentsSoFar == 0 || eventsSoFar <= 0)
        {
            return (int)Math.Min(missingEvents, FirstQueryPageSize);
        }

        var perSegment = (double)eventsSoFar / segmentsSoFar;
        return (int)Math.Clamp(Math.Ceiling(missingEvents / perSegment), 1, MaxQueryPageSize);
    }

    private static ChangeEventLogPage Expired(long after, long oldestAvailable, long? head, string? consistencyToken)
    {
        return new ChangeEventLogPage
        {
            Events = [],
            LastSequence = after,
            IsExpired = true,
            OldestAvailableSequence = oldestAvailable,
            Head = head,
            ConsistencyToken = consistencyToken,
        };
    }

    // The first operation that failed on its own; the others of a failed batch answer 424. -1 when the response names
    // none (a batch refused as a whole).
    private static (int Index, HttpStatusCode Status) FindFailure(TransactionalBatchResponse response)
    {
        for (var index = 0; index < response.Count; index++)
        {
            var status = response[index].StatusCode;

            if (status != HttpStatusCode.FailedDependency && !response[index].IsSuccessStatusCode)
            {
                return (index, status);
            }
        }

        return (-1, response.StatusCode);
    }

    // A 404 of the container or the database, not of an item: the log has no container, so the feature is not set up. A
    // point read answers 404 for a missing item too, so only its substatus tells; a query or a ReadMany never answers 404
    // for items it does not find.
    private static void ThrowIfContainerIsMissing(ResponseMessage response, LogPartition log, bool isPointRead = false)
    {
        if (response.StatusCode != HttpStatusCode.NotFound)
        {
            return;
        }

        var subStatus = GetSubStatus(response);

        if (isPointRead ? subStatus == OwnerResourceNotFound : subStatus != ReadSessionNotAvailable)
        {
            throw new FeatureNotConfiguredException(
                $"The change events of {log} cannot be read or written: the container '{CosmosConstants.EventsContainerName}' does not exist. Run DbCreator (2sInitDb) to create it.",
                ErrorCodes.ChangeEventsNotConfigured);
        }
    }

    private static int GetSubStatus(ResponseMessage response)
    {
        if (response.Headers.TryGetValue(SubStatusHeader, out var value)
            && int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var subStatus))
        {
            return subStatus;
        }

        return 0;
    }

    private static long EstimateBytes(ChangeEventSegmentEntity segment)
    {
        return Encoding.UTF8.GetByteCount(JsonConvert.SerializeObject(segment, SizeSettings)) + SystemPropertiesAllowance;
    }

    private LogPartition Open(string organization, string project, string view)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(organization);
        ArgumentException.ThrowIfNullOrWhiteSpace(project);
        ArgumentException.ThrowIfNullOrWhiteSpace(view);

        var repository = _repositories.GetEventsContainer(organization);
        var partitionKey = PartitionKeys.GetEvents(project, view);
        return new LogPartition(repository, project, view, partitionKey, repository.Key(partitionKey));
    }

    // The records with events, in their order, each once; every record must be of the log's view.
    private List<SegmentDraft> CreateDrafts(LogPartition log, IReadOnlyList<ChangeRecord> records)
    {
        var drafts = new List<SegmentDraft>(records.Count);
        var segmentIds = new HashSet<string>(StringComparer.Ordinal);

        foreach (var record in records)
        {
            ArgumentNullException.ThrowIfNull(record, nameof(records));

            if (!string.Equals(record.Organization, log.Repository.Organization, StringComparison.Ordinal)
                || !string.Equals(record.Project, log.Project, StringComparison.Ordinal)
                || !string.Equals(record.View, log.View, StringComparison.Ordinal))
            {
                throw new ArgumentException(
                    $"The change record {record.Id} is of {record.Organization}/{record.Project}/{record.View}, not of the log of {log}.",
                    nameof(records));
            }

            var events = _mapper.Map(record);
            var segmentId = ChangeEventSegmentEntity.GetId(ChangeEventMapper.GetRecordGuid(record.Id));

            if (events.Count > 0 && segmentIds.Add(segmentId))
            {
                drafts.Add(new SegmentDraft(record.Id, segmentId, events));
            }
        }

        return drafts;
    }

    // The segments of the first pending records numbered from first, at most MaxSegmentsPerBatch and about
    // MaxBatchPayloadBytes with the head, and at least one.
    private List<ChangeEventSegmentEntity> Pack(LogPartition log, IReadOnlyList<SegmentDraft> pending, long first)
    {
        var segments = new List<ChangeEventSegmentEntity>(Math.Min(pending.Count, MaxSegmentsPerBatch));
        long bytes = HeadAllowance;
        var next = first;

        foreach (var draft in pending)
        {
            if (segments.Count == MaxSegmentsPerBatch)
            {
                break;
            }

            var segment = draft.ToSegment(log, next, TimeToLiveInSeconds);
            var size = EstimateBytes(segment);

            if (segments.Count > 0 && bytes + size > MaxBatchPayloadBytes)
            {
                break;
            }

            segments.Add(segment);
            bytes += size;
            next = segment.LastSequence + 1;
        }

        return segments;
    }

    // Moves the pending records whose segments exist into ranges, with the numbers they were given.
    private async Task TakeAppendedAsync(
        LogPartition log,
        List<SegmentDraft> pending,
        Dictionary<string, ChangeEventRange> ranges,
        CancellationToken cancellationToken)
    {
        var items = pending.Select(draft => (draft.SegmentId, log.Key)).ToList();
        using var response = await log.Repository.Container.ReadManyItemsStreamAsync(items, cancellationToken: cancellationToken);
        ThrowIfContainerIsMissing(response, log);
        response.EnsureSuccessStatusCode();

        var found = new Dictionary<string, (long First, long Last)>(StringComparer.Ordinal);

        foreach (var item in ChangeEventJson.Documents(response.Content))
        {
            if (item.Value<string>("id") is { } id
                && string.Equals(item.Value<string>(nameof(ChangeEventSegmentEntity.RecordKind)), ChangeEventSegmentEntity.Kind, StringComparison.Ordinal))
            {
                found[id] = (
                    item.Value<long>(nameof(ChangeEventSegmentEntity.FirstSequence)),
                    item.Value<long>(nameof(ChangeEventSegmentEntity.LastSequence)));
            }
        }

        if (found.Count == 0)
        {
            return;
        }

        pending.RemoveAll(draft =>
        {
            if (!found.TryGetValue(draft.SegmentId, out var numbers))
            {
                return false;
            }

            ranges[draft.SegmentId] = new ChangeEventRange(draft.RecordId, numbers.First, numbers.Last);
            return true;
        });
    }

    private async Task<(HeadState? Head, string? SessionToken)> ReadHeadAsync(LogPartition log, string? sessionToken, CancellationToken cancellationToken)
    {
        using var response = await log.Repository.Container.ReadItemStreamAsync(
            ChangeEventHeadEntity.HeadId,
            log.Key,
            new ItemRequestOptions { SessionToken = sessionToken },
            cancellationToken);

        ThrowIfContainerIsMissing(response, log, isPointRead: true);

        // only a missing item is a log without a head yet; any other 404 (a session the replica has not reached) throws
        if (response.StatusCode == HttpStatusCode.NotFound && GetSubStatus(response) == 0)
        {
            return (null, response.Headers.Session);
        }

        response.EnsureSuccessStatusCode();
        var head = ChangeEventJson.Deserialize<ChangeEventHeadEntity>(ChangeEventJson.Load(response.Content));
        return (new HeadState(head, response.Headers.ETag), response.Headers.Session);
    }

    // The segments that hold events above after (and from through down), in their order, until they hold limit events.
    // Each query page starts after the last segment of the one before (the segments do not overlap, so LastSequence
    // orders and separates them) and takes about as many segments as the missing events need: a read of 100 events among
    // segments of 99 loads two segments, not a page of 25.
    private async Task<SegmentRead> QuerySegmentsAsync(
        LogPartition log,
        long after,
        long through,
        int limit,
        string? sessionToken,
        CancellationToken cancellationToken)
    {
        var text = "SELECT TOP @top * FROM c WHERE c.Organization = @organization AND c.RecordKind = @kind AND c.LastSequence > @after"
                   + (through == long.MaxValue ? string.Empty : " AND c.FirstSequence <= @through")
                   + " ORDER BY c.LastSequence";

        var segments = new List<ChangeEventSegmentEntity>();
        var events = 0L;
        var cursor = after;
        var token = sessionToken;
        string? lastToken = null;

        while (events < limit)
        {
            var pageSize = NextQueryPageSize(limit - events, events, segments.Count);
            var query = log.Repository
                .WithOrganization(new QueryDefinition(text))
                .WithParameter("@top", pageSize)
                .WithParameter("@kind", ChangeEventSegmentEntity.Kind)
                .WithParameter("@after", cursor);

            if (through != long.MaxValue)
            {
                query = query.WithParameter("@through", through);
            }

            var options = log.Repository.QueryOptions(log.PartitionKey, pageSize);
            options.SessionToken = token;

            var page = 0;
            using var iterator = log.Repository.Container.GetItemQueryStreamIterator(query, requestOptions: options);

            while (iterator.HasMoreResults)
            {
                using var response = await iterator.ReadNextAsync(cancellationToken);
                ThrowIfContainerIsMissing(response, log);
                response.EnsureSuccessStatusCode();
                lastToken = response.Headers.Session ?? lastToken;
                token = lastToken ?? token;

                foreach (var item in ChangeEventJson.Documents(response.Content))
                {
                    var segment = ChangeEventJson.Deserialize<ChangeEventSegmentEntity>(item);
                    segments.Add(segment);
                    page++;
                    cursor = Math.Max(cursor, segment.LastSequence);
                    events += Math.Min(segment.LastSequence, through) - Math.Max(segment.FirstSequence, after + 1) + 1;
                }
            }

            Interlocked.Add(ref _loadedSegments, page);

            // fewer segments than asked for: there are no more
            if (page < pageSize)
            {
                break;
            }
        }

        return new SegmentRead(segments, lastToken);
    }

    // One view's log: its scope in the container events and its partition.
    private sealed record class LogPartition(OrganizationContainer Repository, string Project, string View, string PartitionKey, PartitionKey Key)
    {
        public override string ToString() => $"{Repository.Organization}/{Project}/{View}";
    }

    private sealed record class HeadState(ChangeEventHeadEntity Entity, string ETag);

    private sealed record class SegmentRead(IReadOnlyList<ChangeEventSegmentEntity> Segments, string? SessionToken);

    // The events of one record before they have numbers.
    private sealed record class SegmentDraft(string RecordId, string SegmentId, IReadOnlyList<ChangeCloudEvent> Events)
    {
        public ChangeEventSegmentEntity ToSegment(LogPartition log, long firstSequence, int timeToLiveInSeconds)
        {
            return new ChangeEventSegmentEntity
            {
                Id = SegmentId,
                Organization = log.Repository.Organization,
                PartitionKey = log.PartitionKey,
                Project = log.Project,
                View = log.View,
                RecordId = RecordId,
                FirstSequence = firstSequence,
                LastSequence = firstSequence + Events.Count - 1,
                Events = Events
                    .Select((change, index) => change with { Sequence = ChangeEventSequence.Format(firstSequence + index) })
                    .ToList(),
                TimeToLiveInSeconds = timeToLiveInSeconds,
            };
        }
    }
}
