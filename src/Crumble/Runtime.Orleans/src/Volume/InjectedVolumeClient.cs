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
    [ThreadStatic]
    private static bool _isCreatingContext;

    private readonly IVolumeClient _client = factory.CreateClient(contextProvider.GetExecutionContext(), CreateContext(services));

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

    /// <summary>
    /// The container does not see what the context needs, so it cannot refuse a context that needs its own client: the two
    /// would create each other until the thread waits for itself, without an error.
    /// </summary>
    private static TContext CreateContext(IServiceProvider services)
    {
        if (_isCreatingContext)
        {
            throw new InvalidOperationException(
                $"The volume context {typeof(TContext)} needs its own volume client, IVolumeClient<{typeof(TContext).Name}>, itself or through one of its services. Move the context to a class that does not use the client.");
        }

        _isCreatingContext = true;

        try
        {
            return ActivatorUtilities.GetServiceOrCreateInstance<TContext>(services);
        }
        finally
        {
            _isCreatingContext = false;
        }
    }
}
