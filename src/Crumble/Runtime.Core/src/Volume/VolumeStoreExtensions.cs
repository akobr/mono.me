using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace _42.Crumble;

/// <summary>For a store of volumes, such as a file system or a storage account.</summary>
public static class VolumeStoreExtensions
{
    /// <summary>Adds a store. Each <see cref="IVolumeClient"/> then comes from the store that its volume is in.</summary>
    /// <typeparam name="TFactory">Creates the clients of the volumes in this store.</typeparam>
    /// <returns>The map, which the store adds its volumes to.</returns>
    public static OptionsBuilder<VolumeMap> AddVolumeStore<TFactory>(this IServiceCollection @this, string store)
        where TFactory : class, IVolumeClientFactory
    {
        @this.TryAddKeyedSingleton<IVolumeClientFactory, TFactory>(store);
        @this.Replace(ServiceDescriptor.Singleton<IVolumeClientFactory, MappedVolumeClientFactory>());

        return @this.AddVolumeMap();
    }

    /// <summary>Adds the map of an application, for what needs to know the stores and is none itself.</summary>
    public static OptionsBuilder<VolumeMap> AddVolumeMap(this IServiceCollection @this)
    {
        @this.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<VolumeMap>, VolumeMapValidator>());

        return @this.AddOptions<VolumeMap>().ValidateOnStart();
    }
}
