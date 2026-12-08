using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace _42.Platform.Storyteller.Deleting;

public static class DeletionEntryPoint
{
    // The settings of deleting (section "Deletion"), checked on start, and the default protection (nothing is
    // protected; the API replaces it with the exhibition's). The storage adds the service, the state reader and the
    // worker.
    public static IServiceCollection AddDeletionOptions(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<DeletionOptions>()
            .Bind(configuration.GetSection(DeletionOptions.SectionName))
            .Validate(
                options => options.IsRetentionValid,
                $"{DeletionOptions.SectionName}:{nameof(DeletionOptions.RetentionDays)} must be between {DeletionOptions.MinRetentionDays} and {DeletionOptions.MaxRetentionDays}.")
            .Validate(
                options => options.IsBudgetValid,
                $"{DeletionOptions.SectionName}:{nameof(DeletionOptions.MaxRequestUnitsPerSecond)} must be between {DeletionOptions.MinMaxRequestUnitsPerSecond} and {DeletionOptions.MaxMaxRequestUnitsPerSecond}.")
            .ValidateOnStart();

        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<IDeletionProtection>(NoDeletionProtection.Instance);
        return services;
    }
}
