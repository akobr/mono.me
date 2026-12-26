using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace _42.Crumble;

public static class EntryPoint
{
    /// <summary>
    /// Runs the crumbs with a <see cref="MessageActionAttribute"/> for the messages of their Azure Storage queues. Each
    /// silo polls the queues of its own crumbs, from its start until it stops.
    /// </summary>
    /// <remarks>
    /// The silo also needs a <c>QueueServiceClient</c> in its services and a default grain storage. The queues must exist,
    /// only a missing poison queue is created.
    /// </remarks>
    public static IServiceCollection AddMessageActions(this IServiceCollection @this, Action<MessagePoolingSettings>? configure = null)
    {
        var settings = @this.AddOptions<MessagePoolingSettings>().ValidateOnStart();

        if (configure is not null)
        {
            settings.Configure(configure);
        }

        @this.TryAddEnumerable(
        [
            ServiceDescriptor.Singleton<IValidateOptions<MessagePoolingSettings>, MessagePoolingSettingsValidator>(),
            ServiceDescriptor.Singleton<ILifecycleParticipant<ISiloLifecycle>, MessageActionsBootstrap>(),
        ]);

        return @this;
    }
}
