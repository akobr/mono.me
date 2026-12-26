using _42.Platform.Storyteller.Accessing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Moq;

namespace _42.Platform.Storyteller.Access.Certificates.Azure.KeyVault.UnitTests;

// What MachineAuth:Authority registers, and which deployments may start with it.
public class CertificateAuthorityEntryPointTests
{
    private const string Kind = "MachineAuth:Authority:Kind";
    private const string AcceptsCertificates = "MachineAuth:IsCertificateHeaderFromClientAllowed";
    private const string Vault = "AzureKeyVaults:default";

    [Theory]
    [InlineData(null)]
    [InlineData("Cosmos")]
    [InlineData("Configuration")]
    public void ALocalKind_KeepsTheLocalAuthority(string? kind)
    {
        using var services = Build("Development", (Kind, kind));

        services.GetRequiredService<ICertificateAuthorityProvider>().ShouldBeOfType<LocalCertificateAuthorityProvider>();
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    public void KeyVault_ReplacesTheLocalAuthority(string environment)
    {
        using var services = Build(environment, (Kind, "KeyVault"), (Vault, "https://vault.test/"), (AcceptsCertificates, "true"));

        services.GetRequiredService<ICertificateAuthorityProvider>().ShouldBeOfType<KeyVaultCertificateAuthorityProvider>();
        services.GetRequiredService<IOptions<MachineAuthenticationOptions>>().Value.Authority.Kind.ShouldBe(CertificateAuthorityKind.KeyVault);
    }

    [Fact]
    public void TheVaultAndTheKey_AreConfigurable()
    {
        using var services = Build(
            "Development",
            (Kind, "KeyVault"),
            ("MachineAuth:Authority:KeyVault:VaultName", "machines"),
            ("MachineAuth:Authority:KeyVault:KeyName", "another-ca"),
            ("AzureKeyVaults:machines", "https://machines.test/"));

        services.GetRequiredService<ICertificateAuthorityProvider>().ShouldBeOfType<KeyVaultCertificateAuthorityProvider>();
        services.GetRequiredService<IOptions<KeyVaultCertificateAuthorityOptions>>().Value.KeyName.ShouldBe("another-ca");
    }

    // Whatever the environment and the kinds: the first certificate must not be the one to find out.
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("vault.test")]
    [InlineData("http://vault.test/")]
    public void KeyVaultWithoutAVault_StopsTheStart(string? address)
    {
        var exception = Should.Throw<InvalidOperationException>(() => Build("Development", (Kind, "KeyVault"), (Vault, address)));

        exception.Message.ShouldContain("AzureKeyVaults:default");
    }

    [Theory]
    [InlineData("Vault")]
    [InlineData("7")]
    public void AnUnknownKind_StopsTheStart(string kind)
    {
        Should.Throw<InvalidOperationException>(() => Build("Development", (Kind, kind))).Message.ShouldContain("MachineAuth:Authority:Kind");
    }

    [Fact]
    public void TheEmulator_IsRefusedInProduction()
    {
        Should.Throw<InvalidOperationException>(() => Build(
            "Production",
            (Kind, "KeyVault"),
            (Vault, "https://localhost:8443/"),
            ("KeyValues:Protection:Emulator", "true")));
    }

    [Theory]
    [InlineData("Production", "Cosmos")]
    [InlineData("Production", "Configuration")]
    [InlineData("Staging", "Cosmos")]
    public void OutsideDevelopment_ALocalKeyStopsTheStart(string environment, string kind)
    {
        var failure = Validate(environment, (Kind, kind), (AcceptsCertificates, "true")).ShouldHaveSingleItem();

        failure.ShouldContain($"MachineAuth:Authority:Kind {kind}");
        failure.ShouldContain("MachineAuth:DisabledCredentialKinds");
    }

    // Production refuses the emulator for every key (TheEmulator_IsRefusedInProduction).
    [Theory]
    [InlineData("Staging", 1)]
    [InlineData("Development", 0)]
    public void OutsideDevelopment_TheEmulatorStopsTheStart(string environment, int failures)
    {
        var settings = new (string Key, string? Value)[]
        {
            (Kind, "KeyVault"),
            (Vault, "https://localhost:8443/"),
            (AcceptsCertificates, "true"),
            ("KeyValues:Protection:Emulator", "true"),
        };

        Validate(environment, settings).Count(failure => failure.Contains("KeyValues:Protection:Emulator")).ShouldBe(failures);
        Validate(
            environment,
            [
                .. settings,
                ("MachineAuth:DisabledCredentialKinds:0", "Certificate"),
                ("MachineAuth:DisabledCredentialKinds:1", "CertificateAndApiKey"),
            ]).ShouldBeEmpty();
    }

    // One kind with a certificate is enough.
    [Theory]
    [InlineData("Certificate")]
    [InlineData("CertificateAndApiKey")]
    public void OutsideDevelopment_OneCertificateKindTurnedOff_StillNeedsTheVault(string turnedOff)
    {
        Validate("Production", (AcceptsCertificates, "true"), ("MachineAuth:DisabledCredentialKinds:0", turnedOff)).ShouldHaveSingleItem();
    }

    [Fact]
    public void OutsideDevelopment_CertificatesThatNobodyCouldPresent_StopTheStart()
    {
        var failure = Validate("Production", (Kind, "KeyVault"), (Vault, "https://vault.test/")).ShouldHaveSingleItem();

        failure.ShouldContain(AcceptsCertificates);
        failure.ShouldContain("MachineAuth:DisabledCredentialKinds");
    }

    // Production before client certificates are turned on there (functions.bicep).
    [Fact]
    public void WithTheCertificateKindsTurnedOff_ALocalKindStarts()
    {
        Validate(
            "Production",
            (Kind, "Cosmos"),
            (AcceptsCertificates, "false"),
            ("MachineAuth:DisabledCredentialKinds:0", "Certificate"),
            ("MachineAuth:DisabledCredentialKinds:1", "CertificateAndApiKey")).ShouldBeEmpty();
    }

    [Fact]
    public void Development_StartsWithTheDefaults()
    {
        Validate("Development").ShouldBeEmpty();
    }

    private static IReadOnlyList<string> Validate(string environment, params (string Key, string? Value)[] settings)
    {
        using var services = Build(environment, settings);

        try
        {
            // What the host calls when it starts; it checks only options with ValidateOnStart.
            services.GetRequiredService<IStartupValidator>().Validate();
            return [];
        }
        catch (OptionsValidationException exception)
        {
            return [.. exception.Failures];
        }
    }

    // As the API registers it.
    private static ServiceProvider Build(string environment, params (string Key, string? Value)[] settings)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(settings.Select(setting => KeyValuePair.Create(setting.Key, setting.Value)))
            .Build();
        var host = new Mock<IHostEnvironment>();
        host.SetupGet(value => value.EnvironmentName).Returns(environment);

        return new ServiceCollection()
            .AddLogging()
            .AddApiKeyMachineAccess()
            .AddCertificateMachineAccess(configuration)
            .AddCertificateAuthority(configuration, host.Object)
            .BuildServiceProvider();
    }
}
