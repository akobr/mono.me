namespace _42.Crumble;

/// <summary>
/// Stands in for the store of an application that has registered none. A client that does nothing would lose what a crumb
/// writes, and would tell it that no entity exists.
/// </summary>
internal sealed class MissingVolumeClientFactory : IVolumeClientFactory
{
    public IVolumeClient CreateClient(ICrumbExecutionContext crumbContext, IVolumeContext? volumeContext = null)
    {
        throw new InvalidOperationException(
            "The application has no store for its volumes, so no crumb can get a volume client. Register a store, for example with AddBlobVolumes() or AddFileVolume().");
    }
}
