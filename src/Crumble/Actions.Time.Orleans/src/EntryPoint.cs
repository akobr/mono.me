using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace _42.Crumble;

public static class EntryPoint
{
    /// <summary>
    /// Starts the scheduler of the time triggers with the silo. The silo needs a reminder service and a default grain
    /// storage.
    /// </summary>
    /// <param name="this">The services of the silo.</param>
    /// <returns>The same services.</returns>
    public static IServiceCollection AddTimeActions(this IServiceCollection @this)
    {
        @this.TryAddEnumerable(ServiceDescriptor.Singleton<ILifecycleParticipant<ISiloLifecycle>, TimeActionsBootstrap>());
        @this.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<TimeActionsSettings>, TimeActionsSettingsValidator>());
        @this.AddOptions<TimeActionsSettings>().ValidateOnStart();
        return @this;
    }
}
