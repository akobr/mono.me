using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace _42.Platform.Storyteller.KeyValues.Azure.KeyVault.UnitTests;

// The start refuses a configuration that lets the Standard and the HSM level share their keys (424-597).
public class KeyValueProtectionEntryPointTests
{
    private const string Vault = "https://one.vault.azure.net/";

    private static readonly (string Key, string Value) StandardVault = ("AzureKeyVaults:default", Vault);
    private static readonly (string Key, string Value) PremiumVault = ("AzureKeyVaults:premium", Vault);
    private static readonly (string Key, string Value) SharedPrefix = ("KeyValues:Protection:Hsm:KeyNamePrefix", "kek-");

    [Fact]
    public void TheDefaults_GiveTheHsmLevelKeyNamesOfItsOwn()
    {
        using var services = Add(StandardVault, PremiumVault).BuildServiceProvider();

        var protection = services.GetRequiredService<IOptions<KeyValueOptions>>().Value.Protection;
        protection.Standard.KeyNamePrefix.Should().Be("kek-");
        protection.Hsm.KeyNamePrefix.Should().Be("hsm-");
        protection.Hsm.VaultName.Should().Be("premium", "a configured section keeps the other defaults");
    }

    [Theory]
    [InlineData(Vault, "kek-")]
    [InlineData("https://ONE.vault.azure.net", "KEK-")]
    public void OneVaultAndOnePrefix_AreRefused_WithTheSettingsToChange(string premium, string prefix)
    {
        var add = () => Add(StandardVault, ("AzureKeyVaults:premium", premium), ("KeyValues:Protection:Hsm:KeyNamePrefix", prefix));

        add.Should().Throw<InvalidOperationException>().Which.Message.Should()
            .Contain("AzureKeyVaults:default").And.Contain("AzureKeyVaults:premium")
            .And.Contain("KeyValues:Protection:Standard:KeyNamePrefix").And.Contain("KeyValues:Protection:Hsm:KeyNamePrefix");
    }

    [Fact]
    public void AnOrganizationsVault_ThatIsTheStandardOne_IsRefusedToo()
    {
        var add = () => Add(StandardVault, SharedPrefix, ("AzureKeyVaults:premium", "https://two.vault.azure.net/"), ("KeyValues:Protection:OrganizationManagedHsms:acme", Vault));

        add.Should().Throw<InvalidOperationException>().WithMessage("*KeyValues:Protection:OrganizationManagedHsms:acme*");
    }

    [Fact]
    public void TheEmulator_IsCheckedToo()
    {
        var add = () => Add(StandardVault, PremiumVault, SharedPrefix, ("KeyValues:Protection:Emulator", "true"));

        add.Should().Throw<InvalidOperationException>().WithMessage("*would share their keys*");
    }

    [Fact]
    public void OnePrefix_IsFineInTwoVaults_AndWithoutOneOfThem()
    {
        var twoVaults = () => Add(StandardVault, SharedPrefix, ("AzureKeyVaults:premium", "https://two.vault.azure.net/"), ("KeyValues:Protection:OrganizationManagedHsms:acme", "https://acme.managedhsm.azure.net/"));
        var standardOnly = () => Add(StandardVault, SharedPrefix, ("AzureKeyVaults:premium", string.Empty), ("KeyValues:Protection:OrganizationManagedHsms:acme", string.Empty));
        var hsmOnly = () => Add(PremiumVault, SharedPrefix);

        twoVaults.Should().NotThrow();
        standardOnly.Should().NotThrow();
        hsmOnly.Should().NotThrow();
    }

    private static IServiceCollection Add(params (string Key, string Value)[] settings)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(settings.ToDictionary(setting => setting.Key, setting => (string?)setting.Value))
            .Build();
        return new ServiceCollection().AddKeyVaultKeyProtection(configuration);
    }
}
