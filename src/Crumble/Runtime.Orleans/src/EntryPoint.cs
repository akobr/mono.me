using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Orleans;

namespace _42.Crumble;

public static class EntryPoint
{
    public static IServiceCollection AddCrumble(this IServiceCollection @this)
    {
        // both registries read their options, which nothing else adds in an application without crumbs
        @this.AddOptions();

        // crumbs registry
        @this.TryAddSingleton<CrumbToGrainRegistry>();
        @this.TryAddSingleton<ICrumbToGrainRegister>(
            services => services.GetRequiredService<CrumbToGrainRegistry>());
        @this.TryAddSingleton<ICrumbToGrainProvider>(
            services => services.GetRequiredService<CrumbToGrainRegistry>());

        // events declared on crumbs, which the grains of the events look up
        @this.TryAddSingleton<IEventRegistry, EventRegistry>();

        // crumbs execution
        @this.TryAddSingleton<ICrumbExecutorFactory, CrumbExecutorFactory>();
        @this.TryAddScoped<ICrumbExecutor>(
            services => services.GetRequiredService<ICrumbExecutorFactory>().CreateExecutor());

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

        // inner logging (tracing of crumb execution)
        @this.TryAddSingleton<ICrumbTracerFactory, DefaultCrumbTracerFactory>();
        @this.TryAddScoped<ICrumbTracer>(
            services => services.GetRequiredService<ICrumbTracerFactory>().CreateLogger());
        @this.TryAddSingleton<IJournalClient, NullJournalClient>();
        @this.TryAddSingleton<JournalGuard>();

        // volume: clients for the context of the running crumb, which a crumb's constructor gets. Such a client has the volume
        // and the folder of its crumb, so it is scoped: a singleton that takes one is refused where scopes are validated
        @this.TryAddSingleton<IVolumeClientFactory, MissingVolumeClientFactory>();
        @this.TryAddScoped<IVolumeClient>(services => services
            .GetRequiredService<IVolumeClientFactory>()
            .CreateClient(services.GetRequiredService<ICrumbExecutionContextProvider>().GetExecutionContext()));
        @this.TryAddScoped(typeof(IVolumeClient<>), typeof(InjectedVolumeClient<>));

        // middlewares
        @this.TryAddSingleton<IMiddlewaresProvider, BlankMiddlewaresProvider>();

        return @this;
    }
}
