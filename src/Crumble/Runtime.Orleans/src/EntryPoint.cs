using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Orleans;

namespace _42.Crumble;

public static class EntryPoint
{
    public static IServiceCollection AddCrumble(this IServiceCollection @this)
    {
        // the crumb-to-grain registry reads its options, which nothing else adds in an application without crumbs
        @this.AddOptions();

        // crumbs registry
        @this.TryAddSingleton<CrumbToGrainRegistry>();
        @this.TryAddSingleton<ICrumbToGrainRegister>(
            services => services.GetRequiredService<CrumbToGrainRegistry>());
        @this.TryAddSingleton<ICrumbToGrainProvider>(
            services => services.GetRequiredService<CrumbToGrainRegistry>());

        // crumbs context: a singleton that gives the context of the crumb running in the current flow,
        // and a filter that sends that context's flags and properties with each call the crumb makes
        @this.TryAddSingleton<ICrumbExecutionContextProvider, OrleansCrumbExecutionContextProvider>();
        @this.TryAddEnumerable(ServiceDescriptor.Singleton<IOutgoingGrainCallFilter, RunningCrumbContextCallFilter>());

        // calls of crumbs by their key: transient as the generated executors, so that both use the same context provider
        // also when an application registers a scoped one, and by a factory, so that a host without Orleans still builds
        @this.TryAddTransient<IFlowClient>(services => new OrleansFlowClient(
            services.GetRequiredService<IGrainFactory>(),
            services.GetRequiredService<ICrumbToGrainProvider>(),
            services.GetRequiredService<ICrumbExecutionContextProvider>()));

        // everything that is the same on each host, and so last: it does not replace what is registered above
        return @this.AddCrumbleCore();
    }
}
