using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace _42.Crumble;

/// <summary>Lets the store of a volume create its client.</summary>
internal sealed class MappedVolumeClientFactory(IServiceProvider services, IOptions<VolumeMap> map) : IVolumeClientFactory
{
    public IVolumeClient CreateClient(ICrumbExecutionContext crumbContext, IVolumeContext? volumeContext = null)
    {
        var volumeKey = crumbContext.GetVolumeKey(volumeContext);
        var volume = map.Value.Find(volumeKey) ?? throw new InvalidOperationException(
            $"The volume '{volumeKey}' has no store. An application that names its volumes has to name each one, also '{VolumeKeys.Default}', for example with AddFileVolume() or AddBlobVolume().");

        return services.GetRequiredKeyedService<IVolumeClientFactory>(volume.Store).CreateClient(crumbContext, volumeContext);
    }
}
