using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace _42.Crumble;

/// <summary>
/// For the <c>AddVolumeEvents()</c> of a host of one process. It is not public, because an application would find two methods
/// with this name.
/// </summary>
internal static class VolumePollingRegistration
{
    /// <summary>Registers the polling of the volumes. It needs an <see cref="ICrumbHostState"/> from the runtime of the host.</summary>
    public static IServiceCollection AddVolumePolling(this IServiceCollection @this, Action<VolumePoolingSettings>? configure)
    {
        var settings = @this.AddOptions<VolumePoolingSettings>().ValidateOnStart();

        if (configure is not null)
        {
            settings.Configure(configure);
        }

        @this.TryAddSingleton(TimeProvider.System);
        @this.TryAddSingleton<EventSources>();
        @this.TryAddEnumerable(
        [
            ServiceDescriptor.Singleton<IValidateOptions<VolumePoolingSettings>, VolumePoolingSettingsValidator>(),
            ServiceDescriptor.Singleton<IHostedService, VolumeEventsService>(),
        ]);

        return @this;
    }
}
