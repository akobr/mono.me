using _42.Platform.Storyteller.ChangeEvents;

namespace _42.Platform.Storyteller.Api.Functions.UnitTests;

// The cursors of the deliveries in memory, with ETags as the store gives them; every read and write throws Failure while
// it is set.
internal sealed class InMemoryChangeEventCursorStore : IChangeEventCursorStore
{
    private readonly Dictionary<ChangeEventCursorKey, ChangeEventCursor> _cursors = [];
    private int _etag;

    public Exception? Failure { get; set; }

    public ChangeEventCursor Single() => _cursors.Values.ShouldHaveSingleItem();

    public Task<ChangeEventCursor?> GetAsync(ChangeEventCursorKey key, CancellationToken cancellationToken = default)
    {
        return Failure is null ? Task.FromResult(_cursors.GetValueOrDefault(key)) : Task.FromException<ChangeEventCursor?>(Failure);
    }

    public Task<ChangeEventCursor?> TrySaveAsync(ChangeEventCursor cursor, CancellationToken cancellationToken = default)
    {
        if (Failure is not null)
        {
            return Task.FromException<ChangeEventCursor?>(Failure);
        }

        if (_cursors.GetValueOrDefault(cursor.Key)?.ETag != cursor.ETag)
        {
            return Task.FromResult<ChangeEventCursor?>(null);
        }

        var saved = cursor with { ETag = $"\"{++_etag}\"" };
        _cursors[cursor.Key] = saved;
        return Task.FromResult<ChangeEventCursor?>(saved);
    }

    public Task DeleteWebhookCursorsAsync(
        string organization,
        string project,
        string webhookId,
        Func<string, bool>? views = null,
        CancellationToken cancellationToken = default)
    {
        foreach (var key in _cursors.Keys.Where(key => key.WebhookId == webhookId && (views is null || views(key.View))).ToList())
        {
            _cursors.Remove(key);
        }

        return Task.CompletedTask;
    }
}
