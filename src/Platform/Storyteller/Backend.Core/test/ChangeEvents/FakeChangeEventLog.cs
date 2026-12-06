using System.Collections.Concurrent;
using _42.Platform.Storyteller.ChangeEvents;

namespace _42.Platform.Storyteller.Backend.Core.UnitTests.ChangeEvents;

// A log in memory with the numbering of the real one: per view, gapless from 1, and a record appended again keeps its
// numbers. A view can be told to fail its next appends (or every one). Reads behave as the real log's: a page of at most
// limit events after a sequence, full when it took limit of them, expired when the event after the start is gone
// (Expire), ended at a gap with the next event named when events inside it are gone (ExpireRange), empty and not
// expired at or above the head; every read answers a new consistency token.
internal sealed class FakeChangeEventLog : IChangeEventLog
{
    private readonly ConcurrentDictionary<string, ViewLog> _views = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, int> _failures = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, long> _expiredThrough = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, (long From, long Through)> _gaps = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, int> _hidden = new(StringComparer.Ordinal);
    private readonly ChangeEventMapper _mapper = new();
    private int _tokens;

    // Every call: the view and the ids of its records, in the order of the calls.
    public ConcurrentQueue<(string View, IReadOnlyList<string> RecordIds)> Appends { get; } = new();

    // Every read: the view, where it started, its limit and the consistency token it was given.
    public ConcurrentQueue<(string View, long After, int Limit, string? ConsistencyToken)> Reads { get; } = new();

    // The consistency token of the last read or head read.
    public string? LastConsistencyToken { get; private set; }

    public static string ViewKey(string organization, string project, string view) => $"{organization}/{project}/{view}";

    // The next count appends of the view throw; int.MaxValue: every one.
    public void Fail(string organization, string project, string view, int count = int.MaxValue)
    {
        _failures[ViewKey(organization, project, view)] = count;
    }

    // The events of the view up to and including the sequence are gone, as after their retention.
    public void Expire(string organization, string project, string view, long through)
    {
        _expiredThrough[ViewKey(organization, project, view)] = through;
    }

    // The events of the view from one sequence through another are gone while older ones are kept, as when they expired
    // first after the retention was lowered.
    public void ExpireRange(string organization, string project, string view, long from, long through)
    {
        _gaps[ViewKey(organization, project, view)] = (from, through);
    }

    // Reads see the view as a replica behind the one that appended: its newest count events are not visible yet (0: all).
    public void HideNewest(string organization, string project, string view, int count)
    {
        _hidden[ViewKey(organization, project, view)] = count;
    }

    // The sequences of the view's events, in the log's order.
    public IReadOnlyList<long> Sequences(string organization, string project, string view)
    {
        return _views.TryGetValue(ViewKey(organization, project, view), out var log)
            ? log.Events.Select(change => long.Parse(change.Sequence!)).ToList()
            : [];
    }

    public Task<ChangeEventAppendResult> AppendAsync(string organization, string project, string view, IReadOnlyList<ChangeRecord> records, CancellationToken cancellationToken = default)
    {
        var key = ViewKey(organization, project, view);
        Appends.Enqueue((key, records.Select(record => record.Id).ToList()));

        if (_failures.TryGetValue(key, out var remaining) && remaining > 0)
        {
            _failures[key] = remaining == int.MaxValue ? remaining : remaining - 1;
            throw new InvalidOperationException($"The log of {key} is not available.");
        }

        var log = _views.GetOrAdd(key, _ => new ViewLog());
        var ranges = new List<ChangeEventRange>();
        var appended = 0;

        lock (log)
        {
            foreach (var record in records)
            {
                record.Organization.ShouldBe(organization);
                record.Project.ShouldBe(project);
                record.View.ShouldBe(view);

                if (!log.Ranges.TryGetValue(record.Id, out var range))
                {
                    var events = _mapper.Map(record);

                    if (events.Count == 0)
                    {
                        continue;
                    }

                    var first = log.Events.Count + 1L;
                    range = new ChangeEventRange(record.Id, first, first + events.Count - 1);
                    log.Ranges[record.Id] = range;
                    log.Events.AddRange(events.Select((change, index) => change with { Sequence = ChangeEventSequence.Format(first + index) }));
                    appended++;
                }

                ranges.Add(range);
            }

            return Task.FromResult(new ChangeEventAppendResult { Ranges = ranges, Head = log.Events.Count, AppendedRecords = appended });
        }
    }

    public Task<ChangeEventHead> GetHeadAsync(string organization, string project, string view, string? consistencyToken = null, CancellationToken cancellationToken = default)
    {
        return Task.FromResult(new ChangeEventHead(VisibleHead(ViewKey(organization, project, view)), NextToken()));
    }

    public Task<ChangeEventLogPage> ReadAsync(string organization, string project, string view, long after, int limit, string? consistencyToken = null, CancellationToken cancellationToken = default)
    {
        return ReadRangeAsync(organization, project, view, after, long.MaxValue, limit, consistencyToken, cancellationToken);
    }

    public Task<ChangeEventLogPage> ReadRangeAsync(string organization, string project, string view, long after, long through, int limit, string? consistencyToken = null, CancellationToken cancellationToken = default)
    {
        var key = ViewKey(organization, project, view);
        Reads.Enqueue((key, after, limit, consistencyToken));

        var head = VisibleHead(key);
        var token = NextToken();

        if (after >= head)
        {
            return Task.FromResult(new ChangeEventLogPage { Events = [], LastSequence = after, Head = head, ConsistencyToken = token });
        }

        var expiredThrough = _expiredThrough.GetValueOrDefault(key);
        var hasGap = _gaps.TryGetValue(key, out var gap);

        if (hasGap && after + 1 >= gap.From && after + 1 <= gap.Through)
        {
            expiredThrough = Math.Max(expiredThrough, gap.Through);
        }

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

        List<ChangeCloudEvent> events;

        lock (_views[key])
        {
            events = _views[key].Events
                .Skip((int)after)
                .Take((int)Math.Min(limit, Math.Min(through, head) - after))
                .ToList();
        }

        long? nextAvailable = null;

        // a gap inside the page ends it there, unless the page is full before it
        if (hasGap && gap.From > after + 1 && gap.From <= after + events.Count && gap.Through < Math.Min(through, head))
        {
            events = events.Take((int)(gap.From - after - 1)).ToList();
            nextAvailable = gap.Through + 1;
        }

        return Task.FromResult(new ChangeEventLogPage
        {
            Events = events,
            LastSequence = after + events.Count,
            IsFull = events.Count >= limit,
            NextAvailableSequence = nextAvailable,
            ConsistencyToken = token,
        });
    }

    private long Head(string key)
    {
        if (!_views.TryGetValue(key, out var log))
        {
            return 0;
        }

        lock (log)
        {
            return log.Events.Count;
        }
    }

    private long VisibleHead(string key)
    {
        return Math.Max(0, Head(key) - _hidden.GetValueOrDefault(key));
    }

    private string NextToken()
    {
        var token = $"session-{Interlocked.Increment(ref _tokens)}";
        LastConsistencyToken = token;
        return token;
    }

    private sealed class ViewLog
    {
        public Dictionary<string, ChangeEventRange> Ranges { get; } = new(StringComparer.Ordinal);

        public List<ChangeCloudEvent> Events { get; } = [];
    }
}
