using _42.Platform.Storyteller.ChangeEvents;

namespace _42.Platform.Storyteller.Backend.Core.UnitTests.ChangeEvents;

// Cursors in memory with ETags as the store gives them: a write with the ETag of an older read, or a create of a cursor
// that exists, answers null. Can play another worker that writes the cursor between the read and the write of a delivery.
internal sealed class FakeChangeEventCursorStore : IChangeEventCursorStore
{
    private readonly Dictionary<ChangeEventCursorKey, ChangeEventCursor> _cursors = [];
    private int _etag;

    // Every cursor written, in order.
    public List<ChangeEventCursor> Saves { get; } = [];

    // Thrown by every read and write while it is set: the store is not available.
    public Exception? Failure { get; set; }

    // How many of the next writes meet another worker's write first.
    public int ConcurrentWritesLeft { get; set; }

    // Runs once before the next write: another worker that writes the cursor between the read and the write of a delivery.
    public Action? BeforeNextSave { get; set; }

    public ChangeEventCursor? this[ChangeEventCursorKey key] => _cursors.GetValueOrDefault(key);

    // Puts a cursor in as an earlier delivery left it.
    public ChangeEventCursor Put(ChangeEventCursor cursor)
    {
        var stored = cursor with { ETag = $"\"{++_etag}\"" };
        _cursors[cursor.Key] = stored;
        return stored;
    }

    public Task<ChangeEventCursor?> GetAsync(ChangeEventCursorKey key, CancellationToken cancellationToken = default)
    {
        if (Failure is not null)
        {
            return Task.FromException<ChangeEventCursor?>(Failure);
        }

        return Task.FromResult(_cursors.GetValueOrDefault(key));
    }

    public Task<ChangeEventCursor?> TrySaveAsync(ChangeEventCursor cursor, CancellationToken cancellationToken = default)
    {
        if (Failure is not null)
        {
            return Task.FromException<ChangeEventCursor?>(Failure);
        }

        if (BeforeNextSave is { } before)
        {
            BeforeNextSave = null;
            before();
        }

        if (ConcurrentWritesLeft > 0)
        {
            ConcurrentWritesLeft--;
            var current = _cursors.GetValueOrDefault(cursor.Key) ?? new ChangeEventCursor { Key = cursor.Key };
            Put(current);
            return Task.FromResult<ChangeEventCursor?>(null);
        }

        var exists = _cursors.TryGetValue(cursor.Key, out var stored);

        if ((cursor.ETag is null && exists) || (cursor.ETag is not null && (!exists || stored!.ETag != cursor.ETag)))
        {
            return Task.FromResult<ChangeEventCursor?>(null);
        }

        var saved = Put(cursor);
        Saves.Add(saved);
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
