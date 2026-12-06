using Microsoft.Extensions.Options;

namespace _42.Platform.Storyteller.ChangeEvents;

// The reads of the watch of a view's change events (spec 424-49, section 7), without the waiting, which belongs to the
// host. A read takes the events of the log after the watch's position, keeps those of the caller's types that it may
// see, at most MaxEventsPerPage, and moves the position over every event it considered, so the events its filters left
// out never come again. An empty read is "nothing new" or "not visible yet" (a position above the head this reader
// sees, issued from a newer replica): either way the watch waits. Only events after the position that are gone end it
// (410 ResumeTokenExpired).
public sealed class ChangeEventWatcher
{
    // The log pages one read looks through while the filters leave everything out: a page of a few kinds among many
    // other changes comes back with its position moved, and the watch reads on.
    public const int MaxScannedPages = 10;

    private readonly IChangeEventLog _log;
    private readonly IOptions<ChangeEventsOptions> _options;

    public ChangeEventWatcher(IChangeEventLog log, IOptions<ChangeEventsOptions> options)
    {
        _log = log;
        _options = options;
    }

    // Where a watch without a resume token starts: the head this reader sees.
    public Task<ChangeEventHead> GetHeadAsync(string organization, string project, string view, CancellationToken cancellationToken = default)
    {
        return _log.GetHeadAsync(organization, project, view, consistencyToken: null, cancellationToken);
    }

    public async Task<ChangeEventWatchResult> ReadAsync(ChangeEventWatchQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentOutOfRangeException.ThrowIfNegative(query.After);

        var limit = _options.Value.MaxEventsPerPage;
        var events = new List<ChangeCloudEvent>();
        var position = query.After;
        var consistencyToken = query.ConsistencyToken;

        for (var scanned = 0; scanned < MaxScannedPages; scanned++)
        {
            var page = await _log.ReadAsync(query.Organization, query.Project, query.View, position, limit, consistencyToken, cancellationToken);
            consistencyToken = page.ConsistencyToken ?? consistencyToken;

            if (page.IsExpired)
            {
                if (events.Count > 0)
                {
                    // the events found so far are still the caller's; its next read meets the gap
                    return Result(events, position, hasMore: true, consistencyToken);
                }

                throw new GoneException(
                    $"The change events after the resume token are gone: they are kept for {_options.Value.EventRetentionHours} hours. Read the current state again and watch from the head (without a resume token).",
                    ErrorCodes.ResumeTokenExpired);
            }

            foreach (var change in page.Events)
            {
                position = ChangeEventSequence.TryParse(change.Sequence, out var sequence) ? sequence : position + 1;

                if (!query.Types.Matches(change.Type) || query.IsVisible?.Invoke(change) == false)
                {
                    continue;
                }

                events.Add(change);

                if (events.Count >= limit)
                {
                    // the events after this one were not considered, so the next read starts right after it
                    return Result(events, position, hasMore: true, consistencyToken);
                }
            }

            position = Math.Max(position, page.LastSequence);

            if (!page.IsFull)
            {
                return Result(events, position, hasMore: false, consistencyToken);
            }

            if (events.Count > 0)
            {
                return Result(events, position, hasMore: true, consistencyToken);
            }
        }

        return Result(events, position, hasMore: true, consistencyToken);
    }

    private static ChangeEventWatchResult Result(IReadOnlyList<ChangeCloudEvent> events, long position, bool hasMore, string? consistencyToken)
    {
        return new ChangeEventWatchResult
        {
            Events = events,
            LastSequence = position,
            HasMore = hasMore,
            ConsistencyToken = consistencyToken,
        };
    }
}
