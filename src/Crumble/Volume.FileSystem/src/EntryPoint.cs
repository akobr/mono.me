using System.IO.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace _42.Crumble;

public static class EntryPoint
{
    /// <summary>
    /// Makes a folder a volume, for each <see cref="IVolumeClient"/> that a crumb gets and for the events of files. The
    /// application names all its volumes then, also the ones in other stores.
    /// </summary>
    /// <param name="this">The services of the application.</param>
    /// <param name="volumeKey">The key of the volume.</param>
    /// <param name="folder">
    /// The full path of the folder. It can be another one on each server, but all of them must see the same files there.
    /// Nothing creates it, because its place can be the one of a disk that is not mounted. So take a folder on the disk, and
    /// not its mount point, which is often there without the disk.
    /// </param>
    /// <remarks>How models are read and written is in the <see cref="VolumeSettings"/>, for the volumes of all stores.</remarks>
    public static IServiceCollection AddFileVolume(this IServiceCollection @this, string volumeKey, string folder)
    {
        ArgumentException.ThrowIfNullOrEmpty(volumeKey);
        ArgumentException.ThrowIfNullOrEmpty(folder);

        @this.TryAddSingleton<IFileSystem, FileSystem>();
        @this.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<VolumeMap>, FileVolumeValidator>());
        @this.AddVolumeStore<FileVolumeClientFactory>(FileStorage.StoreName).Configure(map => map.Add(new VolumeRegistration(volumeKey, FileStorage.StoreName, folder)));
        return @this;
    }
}
