using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace _42.Platform.Storyteller.Features;

public static class PlansRegistration
{
    // The plans of the section Plans, over the source that the storage registers. Wrong settings stop the start.
    public static IServiceCollection AddOrganizationPlans(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddOptions<PlanOptions>()
            .Bind(configuration.GetSection(PlanOptions.SectionName))
            .ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<PlanOptions>, PlanOptionsValidator>());
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<IOrganizationPlans, OrganizationPlans>();
        return services;
    }

    // No plans, unless the storage or the host has registered them: every registration whose services ask for the plans
    // calls this, so none of them depends on the order of the others.
    public static IServiceCollection TryAddOrganizationPlans(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton<IOrganizationPlans>(UnlimitedOrganizationPlans.Instance);
        return services;
    }
}
