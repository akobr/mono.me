using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace _42.Crumble;

public static class EntryPoint
{
    /// <summary>
    /// Starts the crumbs with a <see cref="VolumeActionAttribute"/> for the new blobs in their Azure Storage containers.
    /// The key of a volume is the name of its container.
    /// </summary>
    /// <remarks>
    /// The silo also needs a <c>BlobServiceClient</c> in its services, a reminder service and a default grain storage. The
    /// client must not have a <c>GeoRedundantSecondaryUri</c>, whose listing can miss new blobs. The trigger does not create
    /// the containers.
    /// </remarks>
    public static IServiceCollection AddVolumeActions(this IServiceCollection @this, Action<VolumePoolingSettings>? configure = null)
    {
        var settings = @this
            .AddOptions<VolumePoolingSettings>()
            .Configure(static options => options.IsTurnedOn = true)
            .ValidateOnStart();

        if (configure is not null)
        {
            settings.Configure(configure);
        }

        @this.TryAddEnumerable(
        [
            ServiceDescriptor.Singleton<IValidateOptions<VolumePoolingSettings>, VolumePoolingSettingsValidator>(),
            ServiceDescriptor.Singleton<ILifecycleParticipant<ISiloLifecycle>, VolumeActionsBootstrap>(),
        ]);

        return @this;
    }
}
