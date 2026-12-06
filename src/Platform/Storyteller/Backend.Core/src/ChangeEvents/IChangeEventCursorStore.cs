namespace _42.Platform.Storyteller.ChangeEvents;

// The cursors of the deliveries (spec 424-49, section 8.4). A cursor is written only with the ETag of its read, so of two
// workers of one view and sink only the first moves it and the other stops.
public interface IChangeEventCursorStore
{
    // Null before the first write.
    Task<ChangeEventCursor?> GetAsync(ChangeEventCursorKey key, CancellationToken cancellationToken = default);

    // Creates the cursor when its ETag is null, else replaces it while it is as that ETag read it, and returns it with the
    // ETag of the write. Null when another worker wrote or deleted it first, or when the webhook of a webhook cursor is
    // gone: a cursor never outlives its webhook.
    Task<ChangeEventCursor?> TrySaveAsync(ChangeEventCursor cursor, CancellationToken cancellationToken = default);

    // Deletes the cursors of a webhook's views that the predicate picks, or of every view without one (the delete of the
    // webhook does that too). A view the webhook stops taking loses its cursor, so taking it again starts at its next
    // signal instead of resending the events of the time between.
    Task DeleteWebhookCursorsAsync(
        string organization,
        string project,
        string webhookId,
        Func<string, bool>? views = null,
        CancellationToken cancellationToken = default);
}
