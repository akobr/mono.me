using _42.Platform.Storyteller.KeyValues.Protection;
using Azure;
using Azure.Security.KeyVault.Keys;
using FluentAssertions;
using Microsoft.Extensions.Options;
using Xunit;

namespace _42.Platform.Storyteller.KeyValues.Azure.KeyVault.IntegrationTests;

// The purge of a project deletes its key-encryption keys (spec 2026-12-06, section 9): the keys its policy recorded and
// the names derived from the project, with and without its instance, each once; a key gone already is not counted; a
// customer's key (Byok) is never deleted; a project created again under the name gets a new key.
[Collection("LowkeyVault")]
public class KeyVaultKeyEraserTests(LowkeyVaultFixture vault)
{
    private static KeyValueScope NewScope() => new("org-erase", $"project-{Guid.NewGuid():N}", Guid.NewGuid().ToString("N")[..12]);

    private static IOptions<KeyValueOptions> Options() => Microsoft.Extensions.Options.Options.Create(new KeyValueOptions
    {
        Protection = new KeyValueProtectionOptions { Emulator = true },
    });

    [Fact]
    public async Task DeleteProjectKeys_DeletesTheRecordedAndTheDerivedKeys_EachOnce()
    {
        var client = vault.CreateClient();
        var provider = KeyVaultKeyProvider.CreateStandard(client, Options());
        var scope = NewScope();
        var legacy = scope with { Instance = null };

        // the key of the instance, recorded in the policy, and a key of the name before instances
        var recorded = await provider.EnsureKeyAsync(scope, new KeyValuePolicy());
        await provider.EnsureKeyAsync(legacy, new KeyValuePolicy());
        var policy = new KeyValuePolicy { Standard = recorded };

        var deleted = await provider.DeleteProjectKeysAsync(scope, policy, TestContext.Current.CancellationToken);

        deleted.Should().Be(2);
        await ShouldBeGoneAsync(client, KeyVaultKeyProvider.GetKeyName("kek-", scope));
        await ShouldBeGoneAsync(client, KeyVaultKeyProvider.GetKeyName("kek-", legacy));

        // a repeated purge finds them deleted
        (await provider.DeleteProjectKeysAsync(scope, policy, TestContext.Current.CancellationToken)).Should().Be(0);
    }

    [Fact]
    public async Task DeleteProjectKeys_WithoutAnyKey_DeletesNothing()
    {
        var provider = KeyVaultKeyProvider.CreateStandard(vault.CreateClient(), Options());

        (await provider.DeleteProjectKeysAsync(NewScope(), null, TestContext.Current.CancellationToken)).Should().Be(0);
    }

    [Fact]
    public async Task DeleteProjectKeys_NeverDeletesTheCustomersKey()
    {
        var client = vault.CreateClient();
        var provider = KeyVaultKeyProvider.CreateStandard(client, Options());
        var scope = NewScope();
        await provider.EnsureKeyAsync(scope, new KeyValuePolicy());
        var customerKey = (await client.CreateRsaKeyAsync(
            new CreateRsaKeyOptions($"customer-{Guid.NewGuid():N}") { KeySize = 2048 },
            TestContext.Current.CancellationToken)).Value;

        // even a policy that recorded the customer's key as its own leaves it alone
        var policy = new KeyValuePolicy
        {
            Standard = new ProtectionKeyInfo { KeyId = new Uri(client.VaultUri, $"keys/{customerKey.Name}").ToString(), CurrentKeyVersion = customerKey.Properties.Version },
            Byok = new ByokSettings { KeyUri = customerKey.Id.ToString(), TenantId = Guid.NewGuid().ToString() },
        };

        var deleted = await provider.DeleteProjectKeysAsync(scope, policy, TestContext.Current.CancellationToken);

        deleted.Should().Be(1);
        (await client.GetKeyAsync(customerKey.Name, cancellationToken: TestContext.Current.CancellationToken)).Value.Name.Should().Be(customerKey.Name);
        await ShouldBeGoneAsync(client, KeyVaultKeyProvider.GetKeyName("kek-", scope));
    }

    [Fact]
    public async Task DeleteProjectKeys_ForgetsTheEnsuredKey_AndANewInstanceGetsANewKey()
    {
        var client = vault.CreateClient();
        var provider = KeyVaultKeyProvider.CreateStandard(client, Options());
        var scope = NewScope();
        var before = await provider.EnsureKeyAsync(scope, new KeyValuePolicy());

        await provider.DeleteProjectKeysAsync(scope, new KeyValuePolicy { Standard = before }, TestContext.Current.CancellationToken);

        // the provider no longer takes the key for ensured: ensuring it again asks the vault, which keeps the deleted
        // key recoverable and refuses its name
        var ensure = () => provider.EnsureKeyAsync(scope, new KeyValuePolicy());
        (await ensure.Should().ThrowAsync<ConflictException>()).Which.ErrorCode.Should().Be(ErrorCodes.Conflict);

        // a project created again under the name has another instance, and so another key
        var successor = scope with { Instance = Guid.NewGuid().ToString("N")[..12] };
        var after = await provider.EnsureKeyAsync(successor, new KeyValuePolicy());
        after.KeyId.Should().NotBe(before.KeyId);
    }

    [Fact]
    public async Task DeleteProjectKeys_OfTheHsmLevel_UsesTheOrganizationsManagedHsm()
    {
        var client = vault.CreateClient();
        var scope = NewScope();
        var dedicated = KeyVaultKeyProvider.CreateHsm(
            null,
            new Dictionary<string, KeyClient>(StringComparer.OrdinalIgnoreCase) { [scope.Organization] = client },
            Options());
        var recorded = await dedicated.EnsureKeyAsync(scope, new KeyValuePolicy());

        // the key the level used before it had a prefix of its own (424-597), which no policy names any more
        var formerName = KeyVaultKeyProvider.GetKeyName(KeyVaultKeyProvider.FormerHsmKeyNamePrefix, scope);
        await client.CreateRsaKeyAsync(new CreateRsaKeyOptions(formerName) { KeySize = 2048 }, TestContext.Current.CancellationToken);

        var deleted = await dedicated.DeleteProjectKeysAsync(
            scope,
            new KeyValuePolicy { Hsm = new HsmSettings { Backend = HsmBackend.ManagedHsm, Key = recorded } },
            TestContext.Current.CancellationToken);

        deleted.Should().Be(2);
        recorded.KeyId.Should().EndWith($"/keys/{KeyVaultKeyProvider.GetKeyName("hsm-", scope)}");
        await ShouldBeGoneAsync(client, KeyVaultKeyProvider.GetKeyName("hsm-", scope));
        await ShouldBeGoneAsync(client, formerName);

        // an organization without a vault of this level has nothing to delete
        var other = scope with { Organization = "org-without-hsm" };
        (await dedicated.DeleteProjectKeysAsync(other, null, TestContext.Current.CancellationToken)).Should().Be(0);
    }

    private static async Task ShouldBeGoneAsync(KeyClient client, string name)
    {
        var read = () => client.GetKeyAsync(name, cancellationToken: TestContext.Current.CancellationToken);
        (await read.Should().ThrowAsync<RequestFailedException>()).Which.Status.Should().Be(404);
    }
}
