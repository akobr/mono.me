using Microsoft.Extensions.DependencyInjection;

namespace _42.Crumble;

/// <summary>
/// The typed volume client that a crumb gets. The container cannot build an open generic service with a function, so this
/// class asks the store for the client of the running crumb and passes all calls on.
/// </summary>
internal sealed class InjectedVolumeClient<TContext>(
    IServiceProvider services,
    ICrumbExecutionContextProvider contextProvider,
    IVolumeClientFactory factory)
    : IVolumeClient<TContext>
    where TContext : IVolumeContext
{
    private readonly IVolumeClient _client = factory.CreateClient(
        contextProvider.GetExecutionContext(),
        ActivatorUtilities.GetServiceOrCreateInstance<TContext>(services));

    public Task<Stream?> GetContent(string path, CancellationToken cancellationToken = default)
    {
        return _client.GetContent(path, cancellationToken);
    }

    public Task WriteContent(string path, Stream content, CancellationToken cancellationToken = default)
    {
        return _client.WriteContent(path, content, cancellationToken);
    }

    public Task<TModel?> GetModel<TModel>(string path, CancellationToken cancellationToken = default)
    {
        return _client.GetModel<TModel>(path, cancellationToken);
    }

    public Task WriteModel<TModel>(string path, TModel model, CancellationToken cancellationToken = default)
    {
        return _client.WriteModel(path, model, cancellationToken);
    }

    public IAsyncEnumerable<string> GetItems(string path, CancellationToken cancellationToken = default)
    {
        return _client.GetItems(path, cancellationToken);
    }
}
