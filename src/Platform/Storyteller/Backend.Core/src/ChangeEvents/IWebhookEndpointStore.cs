namespace _42.Platform.Storyteller.ChangeEvents;

// The webhooks of a project (spec 424-49, section 8.1). Nothing is cached: the trigger and the deliveries run on their own
// instances, and a change must reach them at once. Writes are guarded by the ETag of the read they come from.
public interface IWebhookEndpointStore
{
    // Every webhook of the project, the oldest first: a query of the project's partition.
    Task<IReadOnlyList<WebhookEndpoint>> ListAsync(string organization, string project, CancellationToken cancellationToken = default);

    // How many webhooks the project has, from the store, for the limit of a create.
    Task<int> CountAsync(string organization, string project, CancellationToken cancellationToken = default);

    // Null when the webhook does not exist, also for an id that is not a webhook id.
    Task<WebhookEndpoint?> GetAsync(string organization, string project, string id, CancellationToken cancellationToken = default);

    // Stores a new webhook (its ETag is ignored) and returns it with the ETag of the write.
    Task<WebhookEndpoint> CreateAsync(WebhookEndpoint endpoint, CancellationToken cancellationToken = default);

    // Replaces the webhook while it is as endpoint.ETag read it; null when another write changed or deleted it first.
    Task<WebhookEndpoint?> TryReplaceAsync(WebhookEndpoint endpoint, CancellationToken cancellationToken = default);

    // Deletes the webhook and then the cursors of its deliveries; false when it did not exist.
    Task<bool> DeleteAsync(string organization, string project, string id, CancellationToken cancellationToken = default);
}
