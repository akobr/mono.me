using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.KeyValues;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace _42.Platform.Storyteller.Features;

public static class AvailabilityRegistration
{
    // What the deployment offers, by the app settings alone, unless the host has registered another one. Every registration
    // whose services ask for it calls this, so none of them depends on the order of the others.
    public static IServiceCollection TryAddDeploymentAvailability(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddOptions();
        services.TryAddSingleton<IDeploymentAvailability>(provider => new AppSettingsAvailability(
            provider.GetRequiredService<IOptions<MachineAuthenticationOptions>>().Value,
            provider.GetRequiredService<IOptions<KeyValueOptions>>().Value));
        return services;
    }
}
