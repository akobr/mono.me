using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace _42.Crumble;

public static class EntryPoint
{
    /// <summary>
    /// Makes Azure Blob Storage the store of all volumes, for each <see cref="IVolumeClient"/> that a crumb gets. The key of
    /// a volume is the name of its container.
    /// </summary>
    /// <remarks>The application also needs a <c>BlobServiceClient</c> in its services. Nothing creates the containers.</remarks>
    public static IServiceCollection AddBlobVolumes(this IServiceCollection @this, Action<VolumeSettings>? configure = null)
    {
        var settings = @this.AddOptions<VolumeSettings>();

        if (configure is not null)
        {
            settings.Configure(configure);
        }

        @this.Replace(ServiceDescriptor.Singleton<IVolumeClientFactory, BlobVolumeClientFactory>());
        return @this;
    }
}
