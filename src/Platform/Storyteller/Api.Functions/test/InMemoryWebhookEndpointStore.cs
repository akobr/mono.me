using _42.Platform.Storyteller.ChangeEvents;

namespace _42.Platform.Storyteller.Api.Functions.UnitTests;

// Webhooks in memory with ETags, recording every call, so a test sees whether a handler reached the store.
internal sealed class InMemoryWebhookEndpointStore : IWebhookEndpointStore
{
    private readonly Dictionary<(string Organization, string Project, string Id), WebhookEndpoint> _endpoints = [];
    private int _etag;

    public List<string> Calls { get; } = [];

    public IReadOnlyCollection<WebhookEndpoint> All => _endpoints.Values;

    public WebhookEndpoint Put(WebhookEndpoint endpoint)
    {
        var stored = endpoint with { ETag = $"\"{++_etag}\"" };
        _endpoints[(endpoint.Organization, endpoint.Project, endpoint.Id)] = stored;
        return stored;
    }

    public Task<IReadOnlyList<WebhookEndpoint>> ListAsync(string organization, string project, CancellationToken cancellationToken = default)
    {
        Calls.Add("list");
        IReadOnlyList<WebhookEndpoint> list = [.. _endpoints.Values.Where(endpoint => endpoint.Organization == organization && endpoint.Project == project)];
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
        Calls.Add("create");
        return Task.FromResult(Put(endpoint));
    }

    public Task<WebhookEndpoint?> TryReplaceAsync(WebhookEndpoint endpoint, CancellationToken cancellationToken = default)
    {
        Calls.Add($"replace:{endpoint.Id}");
        var key = (endpoint.Organization, endpoint.Project, endpoint.Id);
        return Task.FromResult(_endpoints.TryGetValue(key, out var stored) && stored.ETag == endpoint.ETag ? Put(endpoint) : null);
    }

    public Task<bool> DeleteAsync(string organization, string project, string id, CancellationToken cancellationToken = default)
    {
        Calls.Add($"delete:{id}");
        return Task.FromResult(_endpoints.Remove((organization, project, id)));
    }
}
