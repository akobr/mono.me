using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace _42.Crumble;

internal static class VolumeEventsExtensions
{
    /// <summary>Turns on the events of the volumes in one store, with settings of its own.</summary>
    public static IServiceCollection AddVolumePooling<TPooling>(this IServiceCollection @this, string store, Action<VolumePoolingSettings>? configure)
        where TPooling : class, IVolumePooling
    {
        var settings = @this
            .AddOptions<VolumePoolingSettings>(store)
            .Configure(static options => options.IsTurnedOn = true)
            .ValidateOnStart();

        if (configure is not null)
        {
            settings.Configure(configure);
        }

        @this.TryAddEnumerable(
        [
            ServiceDescriptor.Singleton<IValidateOptions<VolumePoolingSettings>, VolumePoolingSettingsValidator>(),
            ServiceDescriptor.Singleton<ILifecycleParticipant<ISiloLifecycle>, VolumeEventsBootstrap>(),
            ServiceDescriptor.Singleton<IVolumePooling, TPooling>(),
        ]);

        @this.AddVolumeMap();
        return @this;
    }
}
