using Microsoft.Extensions.DependencyInjection;

namespace _42.Crumble;

public static class EntryPoint
{
    /// <summary>
    /// Makes Azure Blob Storage the store of all volumes, for each <see cref="IVolumeClient"/> that a crumb gets. The key of
    /// a volume is the name of its container. An application that also has volumes in another store names each of its blob
    /// volumes with <see cref="AddBlobVolume"/> instead.
    /// </summary>
    /// <remarks>The application also needs a <c>BlobServiceClient</c> in its services. Nothing creates the containers.</remarks>
    public static IServiceCollection AddBlobVolumes(this IServiceCollection @this, Action<VolumeSettings>? configure = null)
    {
        @this.AddVolumeStore<BlobVolumeClientFactory>(BlobStorage.StoreName).Configure(static map => map.StoreOfAll = BlobStorage.StoreName);

        if (configure is not null)
        {
            @this.Configure(configure);
        }

        return @this;
    }

    /// <summary>Puts one volume into Azure Blob Storage. The application names all its volumes then.</summary>
    /// <param name="this">The services of the application, which also need a <c>BlobServiceClient</c>.</param>
    /// <param name="volumeKey">The key of the volume, which is the name of its container. Nothing creates the container.</param>
    /// <remarks>How models are read and written is in the <see cref="VolumeSettings"/>, for the volumes of all stores.</remarks>
    /// <exception cref="ArgumentException">The key cannot be the name of a container.</exception>
    public static IServiceCollection AddBlobVolume(this IServiceCollection @this, string volumeKey)
    {
        ArgumentNullException.ThrowIfNull(volumeKey);

        if (!BlobStorage.IsContainerName(volumeKey))
        {
            throw new ArgumentException($"The volume '{volumeKey}' cannot be the name of an Azure Storage container: {BlobStorage.ContainerNameRule}.", nameof(volumeKey));
        }

        @this.AddVolumeStore<BlobVolumeClientFactory>(BlobStorage.StoreName).Configure(map => map.Add(new VolumeRegistration(volumeKey, BlobStorage.StoreName)));
        return @this;
    }
}
