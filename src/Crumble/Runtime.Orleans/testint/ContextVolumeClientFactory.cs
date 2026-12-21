namespace _42.Crumble.Runtime.Orleans.IntegrationTests;

/// <summary>Creates a <see cref="ContextVolumeClient"/> for the context it is given.</summary>
public sealed class ContextVolumeClientFactory : IVolumeClientFactory
{
    public IVolumeClient CreateClient(ICrumbExecutionContext crumbContext)
    {
        return new ContextVolumeClient(crumbContext);
    }

    public IVolumeClient<TVolumeContext> CreateClient<TVolumeContext>(ICrumbExecutionContext crumbContext)
        where TVolumeContext : IVolumeContext
    {
        return new ContextVolumeClient<TVolumeContext>(crumbContext);
    }
}
