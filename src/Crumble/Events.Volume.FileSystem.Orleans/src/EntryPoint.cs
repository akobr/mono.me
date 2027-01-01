using Microsoft.Extensions.DependencyInjection;

namespace _42.Crumble;

public static class EntryPoint
{
    /// <summary>
    /// Starts the crumbs with a <see cref="VolumeEventAttribute"/> for the new files in their folders. Each folder needs a
    /// call of <c>AddFileVolume()</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The silo also needs a reminder service and a default grain storage. The storage has 16 bytes for each file, which is
    /// 2 MB for 100,000 files. So Azure Table storage is enough for about 40,000 files in a volume.
    /// </para>
    /// <para>
    /// A program that writes a file slowly should give it a name that no filter matches, and rename it at the end. Otherwise
    /// a crumb can start for half a file, when the last write is older than the <see cref="VolumePoolingSettings.SettlingTime"/>.
    /// </para>
    /// </remarks>
    /// <param name="this">The services of the silo.</param>
    /// <param name="configure">Sets how the volumes in this store are polled.</param>
    public static IServiceCollection AddFileVolumeEvents(this IServiceCollection @this, Action<VolumePoolingSettings>? configure = null)
    {
        return @this.AddVolumePooling<FileVolumePooling>(FileStorage.StoreName, configure);
    }
}
