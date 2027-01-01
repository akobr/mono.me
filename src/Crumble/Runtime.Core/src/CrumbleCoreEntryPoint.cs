using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace _42.Crumble;

public static class CrumbleCoreEntryPoint
{
    /// <summary>
    /// Registers what each host needs to run crumbs. It is for the runtime of a host, which calls it at the end of its own
    /// <c>AddCrumble()</c>: nothing here replaces a service that is already registered. What is missing afterwards is an
    /// <see cref="IFlowClient"/>.
    /// </summary>
    public static IServiceCollection AddCrumbleCore(this IServiceCollection @this)
    {
        // the event registry reads its options, which nothing else adds in an application without crumbs
        @this.AddOptions();

        // events declared on crumbs, which the event implementations look up
        @this.TryAddSingleton<IEventRegistry, EventRegistry>();

        // crumbs execution
        @this.TryAddSingleton<ICrumbExecutorFactory, CrumbExecutorFactory>();
        @this.TryAddScoped<ICrumbExecutor>(
            services => services.GetRequiredService<ICrumbExecutorFactory>().CreateExecutor());

        // crumbs context: a singleton that gives the context of the crumb running in the current flow
        @this.TryAddSingleton<ICrumbExecutionContextProvider, RunningCrumbExecutionContextProvider>();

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
