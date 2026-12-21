using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace _42.Platform.Storyteller.Api.Clients;

public static class ClientsEntryPoint
{
    // A setting that is not valid stops the start; one that comes later from the own configuration is rolled back.
    public static IServiceCollection AddClientsConfiguration(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<ClientsOptions>()
            .Bind(configuration.GetSection(ClientsOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<ClientsOptions>, ClientsOptionsValidator>();
        services.AddSingleton<ClientsRateLimiter>();
        return services;
    }
}
