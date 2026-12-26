namespace _42.Crumble.Runtime.Orleans.IntegrationTests;

/// <summary>Creates a <see cref="ContextVolumeClient"/> for the contexts it is given.</summary>
public sealed class ContextVolumeClientFactory : IVolumeClientFactory
{
    public IVolumeClient CreateClient(ICrumbExecutionContext crumbContext, IVolumeContext? volumeContext = null)
    {
        return new ContextVolumeClient(crumbContext, volumeContext);
    }
}
