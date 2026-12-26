using System;
using System.Text.Json;
using System.Threading.Tasks;
using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Accessing.Model;
using _42.Platform.Storyteller.KeyValues;
using _42.Platform.Storyteller.KeyValues.Policy;
using FluentAssertions;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace _42.Platform.Storyteller.Backend.CosmosDb.UnitTests;

// The machine authentication policy of a project replaces its access point under the ETag it read (spec 424-266
// section 3.6): a concurrent write of the project, such as its settings, is retried once and never dropped.
public class CosmosMachineAuthenticationPolicyStoreTests(Startup startup)
    : BaseTestsClass(startup)
{
    private const string Organization = "mpo-tests";
    private const string OwnerId = "mpo-tests-owner";

    private IAccessService Access => Context.Services.GetRequiredService<IAccessService>();

    private IMachineAuthenticationPolicyStore Policies => Context.Services.GetRequiredService<IMachineAuthenticationPolicyStore>();

    private IKeyValuePolicyStore KeyValuePolicies => Context.Services.GetRequiredService<IKeyValuePolicyStore>();

    private IProjectSettingsService Settings => Context.Services.GetRequiredService<IProjectSettingsService>();

    private CosmosDbOptions CosmosOptions => Context.Services.GetRequiredService<IOptions<CosmosDbOptions>>().Value;

    [Fact]
    public async Task Set_StoresThePolicyAndKeepsTheRestOfTheProject()
    {
        var project = await CreateProjectAsync("Kept.");
        await Settings.SetAsync(Organization, project, DateFormat("dd.mm.yyyy"), ProjectSettingsCondition.None, KeyValueCaller.System());

        await Policies.SetAsync(Organization, project, new MachineAuthenticationPolicy { CredentialKind = MachineCredentialKind.Certificate }, AccessCaller.System);

        (await Policies.GetAsync(Organization, project))!.CredentialKind.Should().Be(MachineCredentialKind.Certificate);
        var point = (await Access.GetAccessPointAsync($"{Organization}.{project}"))!;
        point.MachineAuthentication!.CredentialKind.Should().Be(MachineCredentialKind.Certificate);
        point.Description.Should().Be("Kept.");
        point.AccessMap.Should().Contain(OwnerId, AccountRole.Owner);
        point.Settings!.DateFormat.Should().Be("dd.mm.yyyy");
        point.Settings.Version.Should().Be(1);
    }

    // The settings change between the policy's read and its replace: the replace fails on the ETag, and the retry keeps
    // the change (the upsert before 424-266 dropped it).
    [Fact]
    public async Task Set_SettingsChangedBeforeTheReplace_RetriesAndKeepsThem()
    {
        var project = await CreateProjectAsync();
        var interceptor = new ReplaceInterceptor($"apt.{Organization}.{project}", async replace =>
        {
            if (replace == 1)
            {
                await Settings.SetAsync(Organization, project, DateFormat("mm/dd/yyyy"), ProjectSettingsCondition.None, KeyValueCaller.System());
            }
        });
        using var client = interceptor.CreateClient(CosmosOptions);

        await PoliciesOn(client).SetAsync(Organization, project, new MachineAuthenticationPolicy { CredentialKind = MachineCredentialKind.ApiKey }, AccessCaller.System);

        interceptor.Replaces.Should().Be(2);
        var point = (await Access.GetAccessPointAsync($"{Organization}.{project}"))!;
        point.MachineAuthentication!.CredentialKind.Should().Be(MachineCredentialKind.ApiKey);
        point.Settings!.DateFormat.Should().Be("mm/dd/yyyy");
    }

    [Fact]
    public async Task Set_ChangedBeforeEveryReplace_ThrowsConflict()
    {
        var project = await CreateProjectAsync();
        var formats = new[] { "mm/dd/yyyy", "dd/mm/yyyy" };
        var interceptor = new ReplaceInterceptor($"apt.{Organization}.{project}", replace =>
            Settings.SetAsync(Organization, project, DateFormat(formats[replace - 1]), ProjectSettingsCondition.None, KeyValueCaller.System()));
        using var client = interceptor.CreateClient(CosmosOptions);

        var set = () => PoliciesOn(client).SetAsync(Organization, project, new MachineAuthenticationPolicy { CredentialKind = MachineCredentialKind.ApiKey }, AccessCaller.System);

        (await set.Should().ThrowAsync<ConflictException>()).Which.ErrorCode.Should().Be(ErrorCodes.Conflict);
        interceptor.Replaces.Should().Be(2);
        var point = (await Access.GetAccessPointAsync($"{Organization}.{project}"))!;
        point.MachineAuthentication.Should().BeNull();
        point.Settings!.DateFormat.Should().Be("dd/mm/yyyy");
        point.Settings.Version.Should().Be(2);
    }

    // A write that a check of the stored policy allowed (an actor that may not reveal secrets) names that policy: when the
    // project has another one, also only since the first attempt, the write fails and the other one stays.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Set_WithAnExpectedPolicyThatChangedMeanwhile_ThrowsConflictAndKeepsTheChange(bool isChangedBeforeTheRead)
    {
        var project = await CreateProjectAsync();
        var both = Kinds(MachineCredentialKind.ApiKey, MachineCredentialKind.Federated);
        var onlyApiKey = Kinds(MachineCredentialKind.ApiKey);
        await Policies.SetAsync(Organization, project, both, AccessCaller.System);
        var interceptor = new ReplaceInterceptor($"apt.{Organization}.{project}", async replace =>
        {
            if (replace == 1 && !isChangedBeforeTheRead)
            {
                await Policies.SetAsync(Organization, project, onlyApiKey, AccessCaller.System);
            }
        });
        using var client = interceptor.CreateClient(CosmosOptions);

        if (isChangedBeforeTheRead)
        {
            await Policies.SetAsync(Organization, project, onlyApiKey, AccessCaller.System);
        }

        var set = () => PoliciesOn(client).SetAsync(Organization, project, both with { CertificateLifetimeDays = 90 }, AccessCaller.System, new MachineAuthenticationPrecondition(both, []));

        (await set.Should().ThrowAsync<ConflictException>()).Which.ErrorCode.Should().Be(ErrorCodes.Conflict);
        interceptor.Replaces.Should().Be(isChangedBeforeTheRead ? 0 : 1);
        (await Access.GetAccessPointAsync($"{Organization}.{project}"))!.MachineAuthentication!.EnabledCredentialKinds.Should().Equal(MachineCredentialKind.ApiKey);
    }

    // The check that allowed the write rests on the machines that get secrets too. An Administrator who opens them to every
    // machine meanwhile does not touch the machine policy, and the write fails all the same.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Set_WhenOtherMachinesGetSecretsMeanwhile_ThrowsConflictAndKeepsThePolicy(bool isChangedBeforeTheRead)
    {
        var project = await CreateProjectAsync();
        var federated = Kinds(MachineCredentialKind.Federated);
        await Policies.SetAsync(Organization, project, federated, AccessCaller.System);
        await KeyValuePolicies.SetAsync(Organization, project, new KeyValuePolicy { SecretDeliveryKinds = [SecretDeliveryKind.Federated], Version = 1 }, AccessCaller.System);
        Task OpenSecretsAsync() => KeyValuePolicies.SetAsync(Organization, project, new KeyValuePolicy { SecretDeliveryKinds = [], Version = 2 }, AccessCaller.System);
        var interceptor = new ReplaceInterceptor($"apt.{Organization}.{project}", async replace =>
        {
            if (replace == 1 && !isChangedBeforeTheRead)
            {
                await OpenSecretsAsync();
            }
        });
        using var client = interceptor.CreateClient(CosmosOptions);

        if (isChangedBeforeTheRead)
        {
            await OpenSecretsAsync();
        }

        var set = () => PoliciesOn(client).SetAsync(
            Organization,
            project,
            Kinds(MachineCredentialKind.Federated, MachineCredentialKind.ApiKey),
            AccessCaller.System,
            new MachineAuthenticationPrecondition(federated, [SecretDeliveryKind.Federated]));

        (await set.Should().ThrowAsync<ConflictException>()).Which.ErrorCode.Should().Be(ErrorCodes.Conflict);
        interceptor.Replaces.Should().Be(isChangedBeforeTheRead ? 0 : 1);
        (await Access.GetAccessPointAsync($"{Organization}.{project}"))!.MachineAuthentication!.EnabledCredentialKinds.Should().Equal(MachineCredentialKind.Federated);
    }

    // The policies are compared by their content: the kinds in any order, and an empty policy for a project without one.
    // Another change of the project is still only retried.
    [Fact]
    public async Task Set_WithTheExpectedPolicy_StoresItAndRetriesAnotherChange()
    {
        var project = await CreateProjectAsync();
        await Policies.SetAsync(Organization, project, Kinds(MachineCredentialKind.ApiKey, MachineCredentialKind.Federated), AccessCaller.System, new MachineAuthenticationPrecondition(new MachineAuthenticationPolicy(), []));
        var interceptor = new ReplaceInterceptor($"apt.{Organization}.{project}", async replace =>
        {
            if (replace == 1)
            {
                await Settings.SetAsync(Organization, project, DateFormat("mm/dd/yyyy"), ProjectSettingsCondition.None, KeyValueCaller.System());
            }
        });
        using var client = interceptor.CreateClient(CosmosOptions);
        var expected = Kinds(MachineCredentialKind.Federated, MachineCredentialKind.ApiKey) with { CredentialKind = MachineCredentialKind.ApiKey };

        await PoliciesOn(client).SetAsync(Organization, project, Kinds(MachineCredentialKind.ApiKey), AccessCaller.System, new MachineAuthenticationPrecondition(expected, []));

        interceptor.Replaces.Should().Be(2);
        var point = (await Access.GetAccessPointAsync($"{Organization}.{project}"))!;
        point.MachineAuthentication!.EnabledCredentialKinds.Should().Equal(MachineCredentialKind.ApiKey);
        point.Settings!.DateFormat.Should().Be("mm/dd/yyyy");
    }

    [Fact]
    public async Task Set_UnknownProject_Throws()
    {
        var set = () => Policies.SetAsync(Organization, NewProjectName(), new MachineAuthenticationPolicy { CredentialKind = MachineCredentialKind.ApiKey }, AccessCaller.System);

        await set.Should().ThrowAsync<InvalidOperationException>();
    }

    private static ProjectSettings DateFormat(string format) => new() { DateFormat = format };

    private static MachineAuthenticationPolicy Kinds(params MachineCredentialKind[] kinds) => new() { EnabledCredentialKinds = kinds, CredentialKind = kinds[0] };

    private static string NewProjectName() => $"p-{Guid.NewGuid():N}"[..14];

    // The store on a client of its own, with a ReplaceInterceptor; a cache of its own.
    private CosmosMachineAuthenticationPolicyStore PoliciesOn(CosmosClient client)
    {
        return new CosmosMachineAuthenticationPolicyStore(
            new ContainerRepositoryProvider(new FixedClientProvider(client)),
            Context.Services.GetRequiredService<IOptions<JsonSerializerOptions>>(),
            new MemoryCache(new MemoryCacheOptions()));
    }

    private async Task<string> CreateProjectAsync(string description = null)
    {
        if (await Access.GetAccountAsync(OwnerId) is null)
        {
            await Access.CreateAccountAsync(new AccountCreate
            {
                IdentityId = OwnerId,
                UserName = "mpo-owner@example.com",
                Name = "Owner",
                Organization = Organization,
                Project = "base",
            }, AccessCaller.System);
        }

        var project = NewProjectName();
        await Access.CreateAccessPointAsync(new AccessPointCreate
        {
            Organization = Organization,
            Project = project,
            ProjectDescription = description,
            OwnerId = OwnerId,
        }, AccessCaller.System);
        return project;
    }

    private sealed class FixedClientProvider(CosmosClient client) : ICosmosClientProvider
    {
        public CosmosClient Client => client;
    }
}
