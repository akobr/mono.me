using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Api.OwnConfiguration;
using _42.Platform.Storyteller.Features;
using _42.Platform.Storyteller.KeyValues;
using _42.Platform.Storyteller.Sdk.Configuring;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace _42.Platform.Storyteller.Api.Features;

public static class FeaturesEntryPoint
{
    // What the deployment offers, by the app settings and the section Availability of the API's own configuration, in place
    // of the one of AddCosmosDbAnnotations, which knows the app settings alone. getVariable: the environment when null.
    public static IServiceCollection AddPlatformAvailability(this IServiceCollection services, IHostEnvironment environment, Func<string, string?>? getVariable = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(environment);
        var ownKind = OwnConfigurationEntryPoint.Plan(environment, getVariable ?? Environment.GetEnvironmentVariable)?.MachineKind;

        services.AddSingleton(provider => new PlatformAvailability(
            provider.GetRequiredService<IConfiguration>(),
            provider.GetRequiredService<IOptions<MachineAuthenticationOptions>>(),
            provider.GetRequiredService<IOptions<KeyValueOptions>>(),
            provider.GetRequiredService<IStorytellerConfigurationRefresherProvider>(),
            provider.GetRequiredService<TimeProvider>(),
            provider.GetRequiredService<ILogger<PlatformAvailability>>(),
            ownKind));
        services.Replace(ServiceDescriptor.Singleton<IDeploymentAvailability>(provider => provider.GetRequiredService<PlatformAvailability>()));
        services.AddHostedService(provider => provider.GetRequiredService<PlatformAvailability>());
        services.AddSingleton<OrganizationFeatureStates>();
        return services;
    }
}
