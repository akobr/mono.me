namespace _42.Crumble;

/// <summary>For an application that wants to store nothing: its volumes are empty and forget what is written.</summary>
public class NullVolumeClientFactory : IVolumeClientFactory
{
    public IVolumeClient CreateClient(ICrumbExecutionContext crumbContext, IVolumeContext? volumeContext = null)
    {
        return new NullVolumeClient();
    }
}
