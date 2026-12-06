using _42.Platform.Storyteller.ChangeEvents;

namespace _42.Platform.Storyteller.Backend.Core.UnitTests.ChangeEvents;

// Webhooks in memory with ETags as the store gives them; can play a delivery that changes a webhook between the read and
// the write of a user.
internal sealed class FakeWebhookEndpointStore : IWebhookEndpointStore
{
    private readonly Dictionary<(string Organization, string Project, string Id), WebhookEndpoint> _endpoints = [];
    private int _etag;

    public List<string> Calls { get; } = [];

    // The webhooks whose cursors were deleted with them.
    public List<string> DeletedCursorsOf { get; } = [];

    // How many of the next replaces meet a concurrent change (as a 412 of the store).
    public int ConcurrentChangesLeft { get; set; }

    public IReadOnlyCollection<WebhookEndpoint> All => _endpoints.Values;

    public WebhookEndpoint Single() => _endpoints.Values.ShouldHaveSingleItem();

    // Puts a webhook in as a delivery or an earlier write left it.
    public WebhookEndpoint Put(WebhookEndpoint endpoint)
    {
        var stored = endpoint with { ETag = NextETag() };
        _endpoints[(endpoint.Organization, endpoint.Project, endpoint.Id)] = stored;
        return stored;
    }

    public Task<IReadOnlyList<WebhookEndpoint>> ListAsync(string organization, string project, CancellationToken cancellationToken = default)
    {
        Calls.Add("list");
        IReadOnlyList<WebhookEndpoint> list = _endpoints.Values
            .Where(endpoint => endpoint.Organization == organization && endpoint.Project == project)
            .OrderBy(endpoint => endpoint.Created.At)
            .ToList();
        return Task.FromResult(list);
    }

    public Task<int> CountAsync(string organization, string project, CancellationToken cancellationToken = default)
    {
        Calls.Add("count");
        return Task.FromResult(_endpoints.Values.Count(endpoint => endpoint.Organization == organization && endpoint.Project == project));
    }

    public Task<WebhookEndpoint?> GetAsync(string organization, string project, string id, CancellationToken cancellationToken = default)
    {
        Calls.Add($"get:{id}");
        return Task.FromResult(_endpoints.GetValueOrDefault((organization, project, id)));
    }

    public Task<WebhookEndpoint> CreateAsync(WebhookEndpoint endpoint, CancellationToken cancellationToken = default)
    {
        Calls.Add($"create:{endpoint.Id}");
        endpoint.ETag.ShouldBeNull();
        return Task.FromResult(Put(endpoint));
    }

    public Task<WebhookEndpoint?> TryReplaceAsync(WebhookEndpoint endpoint, CancellationToken cancellationToken = default)
    {
        Calls.Add($"replace:{endpoint.Id}");
        var key = (endpoint.Organization, endpoint.Project, endpoint.Id);

        if (ConcurrentChangesLeft > 0 && _endpoints.TryGetValue(key, out var current))
        {
            ConcurrentChangesLeft--;
            Put(current with { FailedDeliveries = current.FailedDeliveries + 1 });
            return Task.FromResult<WebhookEndpoint?>(null);
        }

        if (!_endpoints.TryGetValue(key, out var stored) || stored.ETag != endpoint.ETag)
        {
            return Task.FromResult<WebhookEndpoint?>(null);
        }

        return Task.FromResult<WebhookEndpoint?>(Put(endpoint));
    }

    public Task<bool> DeleteAsync(string organization, string project, string id, CancellationToken cancellationToken = default)
    {
        Calls.Add($"delete:{id}");

        if (!_endpoints.Remove((organization, project, id)))
        {
            return Task.FromResult(false);
        }

        DeletedCursorsOf.Add(id);
        return Task.FromResult(true);
    }

    private string NextETag() => $"\"{++_etag}\"";
}
