using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Features;
using _42.Platform.Storyteller.KeyValues.Protection;
using Azure;
using Azure.Security.KeyVault.Keys;
using FluentAssertions;
using Microsoft.Extensions.Options;
using Xunit;

namespace _42.Platform.Storyteller.KeyValues.Azure.KeyVault.IntegrationTests;

// The key of a project with an instance (spec 2026-12-06, section 9): the policy store gives the scope with the instance,
// and the write's wrap, the hourly check's ensure and a rotation all reach the key of the instance's name, never the name
// of the project alone. A name whose key the vault keeps soft-deleted is refused as a conflict, not as a server error.
[Collection("LowkeyVault")]
public class KeyVaultInstanceKeyTests(LowkeyVaultFixture vault)
{
    private const string Organization = "org-instance";

    [Fact]
    public async Task Write_WrapsWithTheKeyOfTheProjectsInstance_AtBothLevels()
    {
        var client = vault.CreateClient();
        var standard = KeyVaultKeyProvider.CreateStandard(client, Options());
        var hsm = KeyVaultKeyProvider.CreateHsm(client, new Dictionary<string, KeyClient>(), Options());
        var policies = new InMemoryPolicyStore();
        var project = NewProject();
        var instance = NewInstance();
        policies.SetInstance(Organization, project, instance);
        using var protector = new EnvelopeValueProtector([standard, hsm], policies, Options(), new AppSettingsAvailability());
        var identity = new KeyValueIdentity(Organization, project, "default", "db.password", 1);
        var scope = new KeyValueScope(Organization, project, instance);

        var stored = await protector.ProtectAsync(identity, KeyValueProtection.Standard, "hunter2", null);
        var storedHsm = await protector.ProtectAsync(identity with { Version = 2 }, KeyValueProtection.Hsm, "hunter3", null);

        stored.Encrypted!.KeyId.Should().Contain($"/keys/{KeyVaultKeyProvider.GetKeyName(Standard().KeyNamePrefix, scope)}/");
        storedHsm.Encrypted!.KeyId.Should().Contain($"/keys/{KeyVaultKeyProvider.GetKeyName(Hsm().KeyNamePrefix, scope)}/");
        KeyVaultKeyProvider.GetKeyName(Hsm().KeyNamePrefix, scope).Should().NotBe(KeyVaultKeyProvider.GetKeyName(Standard().KeyNamePrefix, scope), "the levels have a key each, also in one vault");
        (await protector.UnprotectAsync(identity, stored)).Should().Be("hunter2");
        (await protector.UnprotectAsync(identity with { Version = 2 }, storedHsm)).Should().Be("hunter3");

        // nothing was made under the names of the project alone
        await ShouldNotExistAsync(client, KeyVaultKeyProvider.GetKeyName(Standard().KeyNamePrefix, scope with { Instance = null }));
        await ShouldNotExistAsync(client, KeyVaultKeyProvider.GetKeyName(Hsm().KeyNamePrefix, scope with { Instance = null }));
    }

    [Fact]
    public async Task TheHourlyChecksEnsure_AndARotation_OfTheListedScope_UseTheInstancesKey()
    {
        var client = vault.CreateClient();
        var provider = KeyVaultKeyProvider.CreateStandard(client, Options());
        var policies = new InMemoryPolicyStore();
        var project = NewProject();
        var instance = NewInstance();
        policies.SetInstance(Organization, project, instance);
        await policies.SetAsync(Organization, project, new KeyValuePolicy(), AccessCaller.System);
        var keyName = KeyVaultKeyProvider.GetKeyName(Standard().KeyNamePrefix, new KeyValueScope(Organization, project, instance));

        // the scope as the hourly run lists it with the policy, and as the checks of one project read it
        var (_, _, policy, listed) = (await policies.ListAsync()).Single(entry => entry.Project == project);
        listed.Should().Be(await policies.GetScopeAsync(Organization, project));
        listed.Instance.Should().Be(instance);

        var ensured = await provider.EnsureKeyAsync(listed, policy);
        ensured.KeyId.Should().EndWith($"/keys/{keyName}");

        var rotated = await provider.RotateAsync(listed, policy with { Standard = ensured });
        rotated.KeyId.Should().Be(ensured.KeyId);
        rotated.CurrentKeyVersion.Should().NotBe(ensured.CurrentKeyVersion);

        // a fresh provider (another instance of the API) reads the rotated key of the same name
        var info = await KeyVaultKeyProvider.CreateStandard(client, Options()).GetKeyInfoAsync(listed, policy with { Standard = rotated });
        info.KeyId.Should().Be(ensured.KeyId);
        info.CurrentKeyVersion.Should().Be(rotated.CurrentKeyVersion);

        await ShouldNotExistAsync(client, KeyVaultKeyProvider.GetKeyName(Standard().KeyNamePrefix, listed with { Instance = null }));
    }

    [Fact]
    public async Task Ensure_OfANameWhoseKeyIsSoftDeleted_IsAConflict_AndAnotherInstanceIsNot()
    {
        var client = vault.CreateClient();
        var legacy = new KeyValueScope(Organization, NewProject(), Instance: null);
        await KeyVaultKeyProvider.CreateStandard(client, Options()).EnsureKeyAsync(legacy, new KeyValuePolicy());
        var name = KeyVaultKeyProvider.GetKeyName(Standard().KeyNamePrefix, legacy);

        // deleted by an operator (or by the purge of an earlier project of the name): the vault keeps it recoverable
        await client.StartDeleteKeyAsync(name, TestContext.Current.CancellationToken);
        var recreate = () => client.CreateRsaKeyAsync(new CreateRsaKeyOptions(name) { KeySize = 2048 }, TestContext.Current.CancellationToken);
        (await recreate.Should().ThrowAsync<RequestFailedException>()).Which.Status.Should().Be(409, "the emulator, as Key Vault, refuses a recoverable name");

        // a provider that never ensured the key asks the vault and maps its refusal
        var ensure = () => KeyVaultKeyProvider.CreateStandard(client, Options()).EnsureKeyAsync(legacy, new KeyValuePolicy());
        var conflict = (await ensure.Should().ThrowAsync<ConflictException>()).Which;
        conflict.ErrorCode.Should().Be(ErrorCodes.Conflict);
        conflict.Message.Should().Contain(name).And.Contain("still recoverable");

        // the same project created again under the name has an instance, and so a name that is free
        var successor = legacy with { Instance = NewInstance() };
        var created = await KeyVaultKeyProvider.CreateStandard(client, Options()).EnsureKeyAsync(successor, new KeyValuePolicy());
        created.KeyId.Should().EndWith($"/keys/{KeyVaultKeyProvider.GetKeyName(Standard().KeyNamePrefix, successor)}");
    }

    private static IOptions<KeyValueOptions> Options() => Microsoft.Extensions.Options.Options.Create(new KeyValueOptions
    {
        Protection = new KeyValueProtectionOptions { Emulator = true },
    });

    private static string NewProject() => $"project-{Guid.NewGuid():N}";

    private static string NewInstance() => Guid.NewGuid().ToString("N")[..12];

    private static KeyVaultKeyOptions Standard() => Options().Value.Protection.Standard;

    private static KeyVaultKeyOptions Hsm() => Options().Value.Protection.Hsm;

    private static async Task ShouldNotExistAsync(KeyClient client, string name)
    {
        var read = () => client.GetKeyAsync(name, cancellationToken: TestContext.Current.CancellationToken);
        (await read.Should().ThrowAsync<RequestFailedException>()).Which.Status.Should().Be(404);
    }
}
