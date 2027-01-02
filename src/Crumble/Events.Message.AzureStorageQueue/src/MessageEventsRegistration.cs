using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace _42.Crumble;

/// <summary>
/// What the <c>AddMessageEvents()</c> of a host registers. Nothing here is public, because the packages of the hosts have this
/// method, and an application has to find only one.
/// </summary>
internal static class MessageEventsRegistration
{
    /// <summary>Registers what the polling needs on each host: its settings with their check, and the clock.</summary>
    public static IServiceCollection AddMessagePolling(this IServiceCollection @this, Action<MessagePoolingSettings>? configure)
    {
        var settings = @this.AddOptions<MessagePoolingSettings>().ValidateOnStart();

        if (configure is not null)
        {
            settings.Configure(configure);
        }

        @this.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<MessagePoolingSettings>, MessagePoolingSettingsValidator>());
        @this.TryAddSingleton(TimeProvider.System);

        return @this;
    }

    /// <summary>Registers all message events of a host of one process, which has to have a <see cref="ICrumbHostState"/>.</summary>
    public static IServiceCollection AddMessageEventsOfOneProcess(this IServiceCollection @this, Action<MessagePoolingSettings>? configure)
    {
        @this.AddMessagePolling(configure);
        @this.TryAddSingleton<EventSources>();
        @this.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, MessageEventsService>());

        return @this;
    }
}
