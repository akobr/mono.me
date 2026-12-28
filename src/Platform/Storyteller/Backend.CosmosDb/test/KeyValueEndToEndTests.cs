#nullable enable

using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Entities.Access;
using _42.Platform.Storyteller.Features;
using _42.Platform.Storyteller.Json;
using _42.Platform.Storyteller.KeyValues;
using _42.Platform.Storyteller.KeyValues.Policy;
using _42.Platform.Storyteller.KeyValues.Protection;
using Azure.Security.KeyVault.Keys;
using FluentAssertions;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Newtonsoft.Json;
using Xunit;

namespace _42.Platform.Storyteller.Backend.CosmosDb.UnitTests;

// Both stores together: the catalog in the Cosmos emulator, the key-encryption key in Lowkey Vault (Docker). The vault
// is a class fixture, started once for the tests of the class: started for each test, the second test met a vault that
// was still restarting (424-310).
public class KeyValueEndToEndTests(Startup startup, KeyValueEndToEndVault vault)
    : BaseTestsClass(startup), IClassFixture<KeyValueEndToEndVault>
{
    private const string Org = TestConstants.Organization;
    private const string View = Constants.DefaultViewName;

    private readonly Uri _vaultUri = vault.VaultUri;

    [Fact]
    public async Task Secret_WrittenWithTheVaultKey_RoundTripsThroughCosmos()
    {
        var services = Context.Services;
        var options = Options.Create(new KeyValueOptions { Protection = new KeyValueProtectionOptions { Emulator = true } });
        var provider = KeyVaultKeyProvider.CreateStandard(KeyVaultClients.CreateKeyClient(_vaultUri, emulator: true, isProduction: false), options);
        var policies = services.GetRequiredService<IKeyValuePolicyStore>();
        using var protector = new EnvelopeValueProtector([provider], policies, options, new AppSettingsAvailability());
        var keyValues = new CosmosKeyValueService(
            services.GetRequiredService<IContainerRepositoryProvider>(),
            protector,
            policies,
            options,
            services.GetRequiredService<IJsonSerializationSettingsProvider>(),
            services.GetRequiredService<IOptions<JsonSerializerSettings>>(),
            new AppSettingsAvailability(),
            UnlimitedOrganizationPlans.Instance);

        var project = $"kv-e2e-{Guid.NewGuid():N}"[..30];
        var admin = KeyValueCaller.WithSecrets(AuditActor.Account("admin"));

        var written = await keyValues.SetAsync(Org, project, View, "db.password", new KeyValueWrite { Protection = KeyValueProtection.Standard, Value = "hunter2" }, admin);
        await keyValues.SetAsync(Org, project, View, "db.password", new KeyValueWrite { Value = "hunter3" }, admin);

        written.Version.Should().Be(1);
        (await keyValues.GetAsync(Org, project, View, "db.password", new KeyValueReadOptions { Reveal = true }, admin))!.Value.Should().Be("hunter3");
        (await keyValues.GetVersionAsync(Org, project, View, "db.password", 1, reveal: true, admin))!.Value.Should().Be("hunter2");

        var container = services.GetRequiredService<IContainerRepositoryProvider>().GetOrganizationContainer(Org).Container;
        using var response = await container.ReadItemStreamAsync("kv.db.password", PartitionKeys.GetCosmosKeyValues(Org, project, View));
        using var reader = new StreamReader(response.Content, Encoding.UTF8);
        var raw = await reader.ReadToEndAsync();

        raw.Should().NotContain("hunter");
        raw.Should().Contain($"{_vaultUri.Host}");
        // parsed, not matched as text: the vNext emulator returns the stored document formatted
        System.Text.Json.Nodes.JsonNode.Parse(raw)!["Content"]!["Encrypted"]!["Algorithm"]!.GetValue<string>().Should().Be("RSA-OAEP-256");
    }

    // 424-167: the first Standard secret records the vault's key in the project's policy.
    [Fact]
    public async Task FirstStandardSecret_RecordsTheVaultKey()
    {
        var services = Context.Services;
        var options = Options.Create(new KeyValueOptions { Protection = new KeyValueProtectionOptions { Emulator = true } });
        var provider = KeyVaultKeyProvider.CreateStandard(KeyVaultClients.CreateKeyClient(_vaultUri, emulator: true, isProduction: false), options);
        var policies = services.GetRequiredService<IKeyValuePolicyStore>();
        var repositories = services.GetRequiredService<IContainerRepositoryProvider>();
        using var protector = new EnvelopeValueProtector([provider], policies, options, new AppSettingsAvailability());
        var maintenance = new CosmosKeyValueMaintenanceService(policies, [provider], repositories, options, new AppSettingsAvailability());
        var keyValues = new CosmosKeyValueService(
            repositories,
            protector,
            policies,
            options,
            services.GetRequiredService<IJsonSerializationSettingsProvider>(),
            services.GetRequiredService<IOptions<JsonSerializerSettings>>(),
            new AppSettingsAvailability(),
            UnlimitedOrganizationPlans.Instance,
            maintenance: maintenance);

        var project = await Context.CreateProjectWithAccessPointAsync("e2e");
        var admin = KeyValueCaller.WithSecrets(AuditActor.Account("admin"));
        (await policies.GetAsync(Org, project)).Standard.Should().BeNull();

        await keyValues.SetAsync(Org, project, View, "db.password", new KeyValueWrite { Protection = KeyValueProtection.Standard, Value = "hunter2" }, admin);

        var policy = await policies.GetAsync(Org, project);
        var keyName = KeyVaultKeyProvider.GetKeyName(options.Value.Protection.Standard.KeyNamePrefix, await policies.GetScopeAsync(Org, project));
        policy.Standard.Should().NotBeNull();
        policy.Standard!.KeyId.Should().EndWith($"/keys/{keyName}");
        policy.Standard.CurrentKeyVersion.Should().NotBeNullOrEmpty();
        policy.Standard.NextRotationAt.Should().BeAfter(DateTimeOffset.UtcNow.AddDays(300));
        policy.Version.Should().Be(1);

        var container = repositories.GetOrganizationContainer(Org).Container;
        using var response = await container.ReadItemStreamAsync("kv.db.password", PartitionKeys.GetCosmosKeyValues(Org, project, View));
        using var reader = new StreamReader(response.Content, Encoding.UTF8);
        var raw = await reader.ReadToEndAsync();
        raw.Should().Contain($"/keys/{keyName}/{policy.Standard.CurrentKeyVersion}\"", "the envelope was wrapped with the recorded version");
    }

    // 424-390: a project with an instance has keys of its own name, so a project created again under a purged name never
    // meets its predecessor's soft-deleted key. Every path to the vault resolves that name: the hourly check that makes
    // sure of the free Standard key, the wrap of a write, a rotation, the check that notices it and the re-wrap.
    [Fact]
    public async Task ProjectWithAnInstance_TheCheckTheWriteTheRotationAndTheRewrap_UseTheInstancesKey()
    {
        using var services = CreateServices();
        var (client, keyValues, maintenance, policyService, policies) = (services.Client, services.KeyValues, services.Maintenance, services.PolicyService, services.Policies);
        var (project, keyName, legacyName) = await CreateProjectWithInstanceAsync(policies);
        var admin = KeyValueCaller.WithSecrets(AuditActor.Account("admin"));

        var checkedPolicy = await maintenance.CheckKeysAsync(Org, project);
        checkedPolicy.Standard!.KeyId.Should().EndWith($"/keys/{keyName}", "the hourly check creates the key of the instance");

        await keyValues.SetAsync(Org, project, View, "db.password", new KeyValueWrite { Protection = KeyValueProtection.Standard, Value = "hunter2" }, admin);
        (await ReadEnvelopeKeyIdAsync(project)).Should().EndWith($"/keys/{keyName}/{checkedPolicy.Standard.CurrentKeyVersion}");

        var rotated = await policyService.RotateAsync(Org, project, KeyValueProtection.Standard, admin);
        rotated.Standard!.KeyId.Should().Be(checkedPolicy.Standard.KeyId);
        rotated.Standard.CurrentKeyVersion.Should().NotBe(checkedPolicy.Standard.CurrentKeyVersion);

        var noticed = await maintenance.CheckKeysAsync(Org, project, force: true);
        noticed.Standard!.KeyId.Should().Be(checkedPolicy.Standard.KeyId);
        noticed.Standard.CurrentKeyVersion.Should().Be(rotated.Standard.CurrentKeyVersion);

        var rewrap = await maintenance.RewrapAsync(Org, project, KeyValueProtection.Standard);
        rewrap!.LastError.Should().BeNull();
        rewrap.Processed.Should().BeGreaterThan(0);
        (await ReadEnvelopeKeyIdAsync(project)).Should().EndWith($"/keys/{keyName}/{rotated.Standard.CurrentKeyVersion}");
        (await keyValues.GetAsync(Org, project, View, "db.password", new KeyValueReadOptions { Reveal = true }, admin))!.Value.Should().Be("hunter2");

        await ShouldNotExistAsync(client, legacyName);
    }

    // 424-390: the first secret of a project with an instance wraps with the instance's key and records that key.
    [Fact]
    public async Task ProjectWithAnInstance_TheFirstSecret_WrapsWithAndRecordsTheInstancesKey()
    {
        using var services = CreateServices();
        var (client, keyValues, policies) = (services.Client, services.KeyValues, services.Policies);
        var (project, keyName, legacyName) = await CreateProjectWithInstanceAsync(policies);
        var admin = KeyValueCaller.WithSecrets(AuditActor.Account("admin"));

        await keyValues.SetAsync(Org, project, View, "db.password", new KeyValueWrite { Protection = KeyValueProtection.Standard, Value = "hunter2" }, admin);

        var policy = await policies.GetCurrentAsync(Org, project);
        policy.Standard!.KeyId.Should().EndWith($"/keys/{keyName}");
        (await ReadEnvelopeKeyIdAsync(project)).Should().EndWith($"/keys/{keyName}/{policy.Standard.CurrentKeyVersion}");
        await ShouldNotExistAsync(client, legacyName);
    }

    private static async Task ShouldNotExistAsync(KeyClient client, string name)
    {
        var read = () => client.GetKeyAsync(name);
        (await read.Should().ThrowAsync<global::Azure.RequestFailedException>()).Which.Status.Should().Be(404, "no key of the name without the instance was made");
    }

    // The services of a key/value write, its maintenance and its policy over the real store and the vault's Standard key.
    private InstanceServices CreateServices()
    {
        var services = Context.Services;
        var options = Options.Create(new KeyValueOptions { Protection = new KeyValueProtectionOptions { Emulator = true } });
        var client = KeyVaultClients.CreateKeyClient(_vaultUri, emulator: true, isProduction: false);
        var provider = KeyVaultKeyProvider.CreateStandard(client, options);
        var policies = services.GetRequiredService<IKeyValuePolicyStore>();
        var repositories = services.GetRequiredService<IContainerRepositoryProvider>();
        var availability = new AppSettingsAvailability();
        var plans = UnlimitedOrganizationPlans.Instance;
        var protector = new EnvelopeValueProtector([provider], policies, options, availability);
        var maintenance = new CosmosKeyValueMaintenanceService(policies, [provider], repositories, options, availability);
        var policyService = new CosmosKeyValuePolicyService(
            policies,
            [provider],
            repositories,
            options,
            services.GetRequiredService<IMachineAuthenticationPolicyStore>(),
            availability,
            plans);
        var keyValues = new CosmosKeyValueService(
            repositories,
            protector,
            policies,
            options,
            services.GetRequiredService<IJsonSerializationSettingsProvider>(),
            services.GetRequiredService<IOptions<JsonSerializerSettings>>(),
            availability,
            plans,
            maintenance: maintenance);

        return new InstanceServices(client, keyValues, maintenance, policyService, policies, protector);
    }

    // A project's access point as a project created now has it: with its instance.
    private async Task<(string Project, string KeyName, string LegacyKeyName)> CreateProjectWithInstanceAsync(IKeyValuePolicyStore policies)
    {
        var project = $"kv-instance-{Guid.NewGuid():N}"[..24];
        var instance = Guid.NewGuid().ToString("N")[..12];
        var core = Context.Services.GetRequiredService<IContainerRepositoryProvider>().GetCore().Container;
        await core.CreateItemAsync(
            new AccessPointEntity { Key = $"{Org}.{project}", AccessMap = new(), CreatedAt = DateTimeOffset.UtcNow, Instance = instance },
            new PartitionKey(AccessPointEntity.Partition));

        var scope = await policies.GetScopeAsync(Org, project);
        scope.Should().Be(new KeyValueScope(Org, project, instance));
        var prefix = new KeyValueOptions().Protection.Standard.KeyNamePrefix;
        return (project, KeyVaultKeyProvider.GetKeyName(prefix, scope), KeyVaultKeyProvider.GetKeyName(prefix, scope with { Instance = null }));
    }

    // The versioned key id in the stored envelope of the pair db.password.
    private async Task<string> ReadEnvelopeKeyIdAsync(string project)
    {
        var container = Context.Services.GetRequiredService<IContainerRepositoryProvider>().GetOrganizationContainer(Org).Container;
        using var response = await container.ReadItemStreamAsync("kv.db.password", PartitionKeys.GetCosmosKeyValues(Org, project, View));
        response.EnsureSuccessStatusCode();
        using var reader = new StreamReader(response.Content, Encoding.UTF8);
        return System.Text.Json.Nodes.JsonNode.Parse(await reader.ReadToEndAsync())!["Content"]!["Encrypted"]!["KeyId"]!.GetValue<string>();
    }

    private sealed record class InstanceServices(
        KeyClient Client,
        CosmosKeyValueService KeyValues,
        CosmosKeyValueMaintenanceService Maintenance,
        CosmosKeyValuePolicyService PolicyService,
        IKeyValuePolicyStore Policies,
        EnvelopeValueProtector Protector) : IDisposable
    {
        public void Dispose() => Protector.Dispose();
    }
}
