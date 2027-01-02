using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace _42.Crumble.InProcess;

public static class InProcessEntryPoint
{
    /// <summary>Registers the runtime of this host: its way to call a crumb, and what each host has.</summary>
    public static IServiceCollection AddCrumble(this IServiceCollection @this)
    {
        @this.TryAddSingleton<InProcessCrumbRunner>();
        @this.TryAddSingleton<InProcessEvents>();
        @this.TryAddTransient<IFlowClient, InProcessFlowClient>();

        return @this.AddCrumbleCore();
    }
}
