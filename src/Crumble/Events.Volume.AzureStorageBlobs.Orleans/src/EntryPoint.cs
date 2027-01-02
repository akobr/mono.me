using Microsoft.Extensions.DependencyInjection;

namespace _42.Crumble;

public static class EntryPoint
{
    /// <summary>
    /// Starts the crumbs with a <see cref="VolumeEventAttribute"/> for the new blobs in their Azure Storage containers.
    /// It needs a call that says which volumes are there: <c>AddBlobVolumes()</c> or <c>AddBlobVolume()</c>.
    /// </summary>
    /// <remarks>
    /// The silo also needs a <c>BlobServiceClient</c> in its services, a reminder service and a default grain storage. The
    /// client must not have a <c>GeoRedundantSecondaryUri</c>, whose listing can miss new blobs. The polling does not
    /// create the containers.
    /// </remarks>
    /// <param name="this">The services of the silo.</param>
    /// <param name="configure">Sets how the volumes in this store are polled.</param>
    public static IServiceCollection AddBlobVolumeEvents(this IServiceCollection @this, Action<VolumePoolingSettings>? configure = null)
    {
        return @this.AddVolumePooling<BlobVolumePooling>(BlobStorage.StoreName, configure);
    }
}
