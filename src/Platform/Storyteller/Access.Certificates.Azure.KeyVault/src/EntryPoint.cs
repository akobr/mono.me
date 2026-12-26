using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.KeyValues;
using Azure.Security.KeyVault.Keys;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace _42.Platform.Storyteller;

public static class CertificateAuthorityEntryPoint
{
    private const string AuthoritySection = $"{MachineAuthenticationOptions.SectionName}:Authority";
    private const string VaultsSection = "AzureKeyVaults";
    private const string EmulatorSetting = "KeyValues:Protection:Emulator";

    /// <summary>
    /// Picks the machine certificate authority by <c>MachineAuth:Authority:Kind</c>, after <c>AddCertificateMachineAccess</c>:
    /// <c>Cosmos</c> and <c>Configuration</c> keep the local one, <c>KeyVault</c> signs with the key
    /// <c>MachineAuth:Authority:KeyVault:KeyName</c> of the vault <c>AzureKeyVaults:{MachineAuth:Authority:KeyVault:VaultName}</c>.
    /// Outside development the start fails when certificates are on and the authority's key is not in a vault.
    /// </summary>
    public static IServiceCollection AddCertificateAuthority(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<MachineAuthenticationOptions>>(
            new CertificateAuthorityOptionsValidator(environment, configuration.GetValue<bool>(EmulatorSetting))));

        var authority = configuration.GetSection(AuthoritySection).Get<CertificateAuthorityOptions>() ?? new();

        switch (authority.Kind)
        {
            case CertificateAuthorityKind.Cosmos:
            case CertificateAuthorityKind.Configuration:
                return services;

            case CertificateAuthorityKind.KeyVault:
                return services.AddKeyVaultCertificateAuthority(configuration, environment);

            default:
                throw new InvalidOperationException($"{AuthoritySection}:Kind '{authority.Kind}' is not a kind of certificate authority.");
        }
    }

    private static IServiceCollection AddKeyVaultCertificateAuthority(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        var section = configuration.GetSection(KeyVaultCertificateAuthorityOptions.SectionName);
        services.Configure<KeyVaultCertificateAuthorityOptions>(section);

        var options = section.Get<KeyVaultCertificateAuthorityOptions>() ?? new();

        if (string.IsNullOrWhiteSpace(options.KeyName))
        {
            throw new InvalidOperationException($"{KeyVaultCertificateAuthorityOptions.SectionName}:KeyName is empty.");
        }

        // The emulator (Lowkey Vault) and the identity follow the same settings as the vaults of the key/value pairs.
        var keyClient = KeyVaultClients.CreateKeyClient(
            GetVaultUri(configuration, options),
            configuration.GetValue<bool>(EmulatorSetting),
            environment.IsProduction(),
            configuration[KeyValueProtectionEntryPoint.ManagedIdentityClientIdVariable]);

        services.Replace(ServiceDescriptor.Singleton<ICertificateAuthorityProvider>(
            provider => new KeyVaultCertificateAuthorityProvider(
                keyClient,
                provider.GetRequiredService<ICertificateAuthorityStore>(),
                provider.GetRequiredService<IOptions<MachineAuthenticationOptions>>(),
                provider.GetRequiredService<IOptions<KeyVaultCertificateAuthorityOptions>>(),
                provider.GetRequiredService<ILogger<KeyVaultCertificateAuthorityProvider>>())));

        return services;
    }

    // The address is checked at the start: otherwise the first certificate would be the one to find out.
    private static Uri GetVaultUri(IConfiguration configuration, KeyVaultCertificateAuthorityOptions options)
    {
        var address = configuration.GetSection(VaultsSection)[options.VaultName];

        if (!Uri.TryCreate(address, UriKind.Absolute, out var vaultUri) || vaultUri.Scheme != Uri.UriSchemeHttps)
        {
            throw new InvalidOperationException(
                $"{AuthoritySection}:Kind is KeyVault, but {VaultsSection}:{options.VaultName} is not the https address of a vault.");
        }

        return vaultUri;
    }
}
