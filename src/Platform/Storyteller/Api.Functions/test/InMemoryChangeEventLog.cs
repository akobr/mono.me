using _42.Platform.Storyteller.ChangeEvents;

namespace _42.Platform.Storyteller.Api.Functions.UnitTests;

// The logs of the views in memory, read as the real log is read: pages after a sequence, full at their limit, expired
// when the event after the start is gone, empty and not expired at or above the head this instance sees. A view can lag
// (Lag: the instance sees an older head, as a replica behind), expire its oldest events, and fail its head reads. It
// counts the head reads and the reads, so the tests see what the watch and the head monitor cost.
internal sealed class InMemoryChangeEventLog : IChangeEventLog
{
    private static readonly DateTimeOffset Time = new(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);

    private readonly object _gate = new();
    private readonly Dictionary<string, List<ChangeCloudEvent>> _views = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> _expiredThrough = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> _visibleHead = new(StringComparer.Ordinal);
    private int _headReads;
    private int _reads;

    public int HeadReads => Volatile.Read(ref _headReads);

    public int Reads => Volatile.Read(ref _reads);

    // When set, every head read throws it.
    public Exception? HeadFailure { get; set; }

    // The consistency tokens the reads were given, in their order.
    public List<string?> ReadTokens { get; } = [];

    // Appends an event of the short type (annotation.updated, configuration.changed, keyvalue.changed) for the subject;
    // returns its sequence.
    public long Add(string organization, string project, string view, string shortType, string subject)
    {
        lock (_gate)
        {
            var key = Key(organization, project, view);
            var events = Events(key);
            var sequence = events.Count + 1L;
            events.Add(new ChangeCloudEvent
            {
                Id = $"{Guid.CreateVersion7(Time):N}-0",
                Source = $"/organizations/{organization}/projects/{project}/views/{view}",
                Type = ChangeEventTypes.ToFullType(shortType),
                Subject = subject,
                Time = Time,
                Sequence = ChangeEventSequence.Format(sequence),
                Data = new ChangeEventData { Operation = ChangeOperations.Updated, Cause = ChangeCause.Direct },
            });
            return sequence;
        }
    }

    // The instance sees the view's head at this sequence (and no event above it) until Lag is called again; null: all.
    public void Lag(string organization, string project, string view, long? visibleHead)
    {
        lock (_gate)
        {
            var key = Key(organization, project, view);

            if (visibleHead is { } head)
            {
                _visibleHead[key] = head;
            }
            else
            {
                _visibleHead.Remove(key);
            }
        }
    }

    public void Expire(string organization, string project, string view, long through)
    {
        lock (_gate)
        {
            _expiredThrough[Key(organization, project, view)] = through;
        }
    }

    public Task<ChangeEventAppendResult> AppendAsync(string organization, string project, string view, IReadOnlyList<ChangeRecord> records, CancellationToken cancellationToken = default)
    {
        throw new NotSupportedException("The watch never appends.");
    }

    public Task<ChangeEventHead> GetHeadAsync(string organization, string project, string view, string? consistencyToken = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var reads = Interlocked.Increment(ref _headReads);

        if (HeadFailure is { } failure)
        {
            throw failure;
        }

        lock (_gate)
        {
            return Task.FromResult(new ChangeEventHead(VisibleHead(Key(organization, project, view)), $"head-{reads}"));
        }
    }

    public Task<ChangeEventLogPage> ReadAsync(string organization, string project, string view, long after, int limit, string? consistencyToken = null, CancellationToken cancellationToken = default)
    {
        return ReadRangeAsync(organization, project, view, after, long.MaxValue, limit, consistencyToken, cancellationToken);
    }

    public Task<ChangeEventLogPage> ReadRangeAsync(string organization, string project, string view, long after, long through, int limit, string? consistencyToken = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var reads = Interlocked.Increment(ref _reads);
        var token = $"read-{reads}";

        lock (_gate)
        {
            ReadTokens.Add(consistencyToken);
            var key = Key(organization, project, view);
            var head = VisibleHead(key);

            if (after >= head)
            {
                return Task.FromResult(new ChangeEventLogPage { Events = [], LastSequence = after, Head = head, ConsistencyToken = token });
            }

            var expiredThrough = _expiredThrough.GetValueOrDefault(key);

            if (after < expiredThrough)
            {
                return Task.FromResult(new ChangeEventLogPage
                {
                    Events = [],
                    LastSequence = after,
                    IsExpired = true,
                    OldestAvailableSequence = expiredThrough + 1,
                    Head = head,
                    ConsistencyToken = token,
                });
            }

            var events = Events(key)
                .Skip((int)after)
                .Take((int)Math.Min(limit, Math.Min(through, head) - after))
                .ToList();

            return Task.FromResult(new ChangeEventLogPage
            {
                Events = events,
                LastSequence = after + events.Count,
                IsFull = events.Count >= limit,
                ConsistencyToken = token,
            });
        }
    }

    private static string Key(string organization, string project, string view) => $"{organization}/{project}/{view}";

    private List<ChangeCloudEvent> Events(string key)
    {
        if (!_views.TryGetValue(key, out var events))
        {
            events = [];
            _views[key] = events;
        }

        return events;
    }

    private long VisibleHead(string key)
    {
        var head = (long)Events(key).Count;
        return _visibleHead.TryGetValue(key, out var visible) ? Math.Min(visible, head) : head;
    }
}
