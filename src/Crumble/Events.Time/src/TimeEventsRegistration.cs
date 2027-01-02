using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace _42.Crumble;

/// <summary>
/// Registers the time events for a host of one process. It is internal, because the public <c>AddTimeEvents()</c> is in the
/// package of each host, and an application can see this one too.
/// </summary>
internal static class TimeEventsRegistration
{
    public static IServiceCollection AddTimeEventsScheduler(this IServiceCollection @this)
    {
        @this.TryAddSingleton(TimeProvider.System);
        @this.TryAddSingleton<EventSources>();
        @this.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, TimeEventsScheduler>());
        return @this;
    }
}
