using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Features;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace _42.Platform.Storyteller;

public static class CertificateEntryPoint
{
    public static IServiceCollection AddCertificateMachineAccess(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        // Ordering dependency: AddApiKeyMachineAccess() must be called first.
        if (services.All(sd => sd.ImplementationType != typeof(ApiKeyMachineAccessService)
                             && sd.ImplementationFactory?.Method.ReturnType != typeof(ApiKeyMachineAccessService)))
        {
            var hasApiKeyService = services.Any(sd =>
                sd.ServiceType == typeof(ApiKeyMachineAccessService));

            if (!hasApiKeyService)
            {
                throw new InvalidOperationException(
                    "AddApiKeyMachineAccess() must be called before AddCertificateMachineAccess(). " +
                    "The certificate entry point depends on ApiKeyMachineAccessService being registered.");
            }
        }

        services.AddOptions<MachineAuthenticationOptions>()
            .Bind(configuration.GetSection(MachineAuthenticationOptions.SectionName))
            .ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<MachineAuthenticationOptions>, MachineAuthenticationOptionsValidator>());
        services.AddSingleton<IValidateOptions<MachineAuthenticationOptions>>(new EnumListValidator<MachineAuthenticationOptions, MachineCredentialKind>(
            configuration.GetSection($"{MachineAuthenticationOptions.SectionName}:{nameof(MachineAuthenticationOptions.DisabledCredentialKinds)}")));

        services.TryAddDeploymentAvailability();
        services.TryAddOrganizationPlans();

        services.AddSingleton<CertificateMachineAccessService>();
        services.AddSingleton<LocalCertificateAuthority>();
        services.AddSingleton<IClientCertificateAuthority>(p => p.GetRequiredService<LocalCertificateAuthority>());
        services.AddSingleton<ClientCertificateValidator>();
        services.AddSingleton<IClientCertificateValidator>(p => p.GetRequiredService<ClientCertificateValidator>());
        services.AddSingleton<PolicyAwareMachineAccessService>();

        // Replace the IMachineAccessService registration with the policy-aware one.
        services.Replace(ServiceDescriptor.Singleton<IMachineAccessService>(
            p => p.GetRequiredService<PolicyAwareMachineAccessService>()));

        // Ensure IApiKeyValidator is explicitly registered backed by ApiKeyMachineAccessService.
        services.TryAddSingleton<IApiKeyValidator>(
            p => p.GetRequiredService<ApiKeyMachineAccessService>());

        // The local authority by default; AddCertificateAuthority picks it by MachineAuth:Authority:Kind.
        services.TryAddSingleton<ICertificateAuthorityProvider, LocalCertificateAuthorityProvider>();

        services.AddSingleton<SharedCertificateService>();

        // Default to in-memory CA store (for tests); CosmosDb registration replaces this. IClientCertificateStore has no
        // default: it reads the machines, so it comes with their storage (AddCosmosDbAnnotations).
        services.TryAddSingleton<ICertificateAuthorityStore, ConfigurationCertificateAuthorityStore>();

        return services;
    }
}
