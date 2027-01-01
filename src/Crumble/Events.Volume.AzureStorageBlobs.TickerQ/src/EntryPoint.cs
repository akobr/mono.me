using Microsoft.Extensions.DependencyInjection;

namespace _42.Crumble;

public static class EntryPoint
{
    /// <summary>
    /// Starts the crumbs with a <see cref="VolumeEventAttribute"/> for the new blobs in their Azure Storage containers.
    /// The key of a volume is the name of its container.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The application also needs <c>AddCrumble()</c> and a <c>BlobServiceClient</c> in its services. The client must not have a
    /// <c>GeoRedundantSecondaryUri</c>, whose listing can miss new blobs. The polling does not create the containers of the
    /// volumes.
    /// </para>
    /// <para>
    /// How far the polling has come is in the container <c>crumble-volume-events</c> of the same account, in a small blob for each
    /// volume below the name of the application. So the client needs the right to read and write there, and to create this
    /// container when it does not exist. Two applications need different names (<c>IHostEnvironment.ApplicationName</c>), and one
    /// that gets another name begins as at its first start, where the blobs that are there are not new.
    /// </para>
    /// <para>
    /// The application must run only once. Each of several instances would start the crumbs for each blob.
    /// </para>
    /// </remarks>
    public static IServiceCollection AddVolumeEvents(this IServiceCollection @this, Action<VolumePoolingSettings>? configure = null)
    {
        return @this.AddVolumePolling(configure);
    }
}
