using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using TickerQ.Utilities.Entities;
using TickerQ.Utilities.Interfaces.Managers;

namespace _42.Crumble;

public static class EntryPoint
{
    /// <summary>
    /// Registers the runtime of Crumble for an application of one process, in which each call of a crumb is a job of TickerQ.
    /// Call <c>AddTickerQ()</c> before it, and <c>UseTickerQ()</c> on the host that was built.
    /// </summary>
    /// <exception cref="InvalidOperationException"><c>AddTickerQ()</c> was not called before.</exception>
    public static IServiceCollection AddCrumble(this IServiceCollection @this)
    {
        if (!@this.Any(static service => service.ServiceType == typeof(ITimeTickerManager<TimeTickerEntity>)))
        {
            throw new InvalidOperationException(
                "Crumbs run as jobs of TickerQ. Call AddTickerQ() before AddCrumble(), without entities of your own. The order matters, because what is registered last stops first, and the crumbs have to end before TickerQ.");
        }

        @this.AddOptions();

        // the crumbs of the process, and how they run
        @this.TryAddSingleton<TickerQCrumbRunner>();
        @this.TryAddSingleton<ICrumbHostState>(static services => services.GetRequiredService<TickerQCrumbRunner>());
        @this.TryAddSingleton<EventSources>();
        @this.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, CrumbJobsService>());

        // calls of crumbs by their key: transient as the generated executors, so that both use the same context provider
        // also when an application registers a scoped one
        @this.TryAddTransient<IFlowClient>(static services => new TickerQFlowClient(
            services.GetRequiredService<TickerQCrumbRunner>(),
            services.GetRequiredService<ICrumbExecutionContextProvider>()));

        // everything that is the same on each host, and so last: it does not replace what is registered above
        return @this.AddCrumbleCore();
    }
}
