#nullable enable

using System;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Accessing.Model;
using FluentAssertions;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Newtonsoft.Json.Linq;
using Xunit;

namespace _42.Platform.Storyteller.Backend.CosmosDb.UnitTests;

// The machine list of a project reads its partition "{project}.access", which also holds the shared certificates, the
// access audit records and, until they expire, the certificate records of before 424-437. A document is listed when it is
// a machine document, one with an ObjectId: a document of any other kind stays out, also of a kind the list knows nothing
// about (424-115). The three known kinds: AccessAuditOrganizationRecordTests.
public class CosmosMachineListTests(Startup startup)
    : BaseTestsClass(startup)
{
    private const string Org = TestConstants.Organization;

    private static readonly MachineScope[] Scopes = [MachineScope.AnnotationRead, MachineScope.ConfigurationRead];

    private Container Container => Context.Services
        .GetRequiredService<IContainerRepositoryProvider>()
        .GetOrganizationContainer(Org)
        .Container;

    [Fact]
    public async Task GetMachineAccesses_LeavesOutADocumentOfAKindItDoesNotKnow()
    {
        var project = NewProject();
        var access = CreateAccessService(new HashStoringMachineAccessService(CreateHashStore()));
        var machine = await access.CreateMachineAccessAsync(new MachineAccessCreate { Organization = Org, Project = project, Scopes = Scopes }, AccessCaller.System);

        // a kind of document the partition might get later: an id prefix the list has never heard of, and no ObjectId,
        // though its AccessKey makes it look like a machine
        await Container.UpsertItemAsync(
            new JObject
            {
                ["id"] = $"zzz.{Guid.NewGuid():N}",
                ["PartitionKey"] = $"{project}.access",
                ["Organization"] = Org,
                ["Label"] = "not a machine",
                ["AccessKey"] = "***",
            },
            OrganizationKeys.Key(Org, $"{project}.access"));

        (await access.GetMachineAccessesAsync(Org, project)).Select(listed => listed.Id).Should().Equal(machine.Id);
    }

    // The hash store writes an API key machine before the create stores the whole of it, so a create that fails in
    // between leaves this partial document; access-audit.md tells operators to find it in the list and delete it.
    [Fact]
    public async Task GetMachineAccesses_ListsThePartialMachineOfAFailedCreation()
    {
        var project = NewProject();
        var id = Guid.NewGuid().ToString("D");

        await CreateHashStore().StoreAsync(Org, project, id, "hash-1", Scopes);

        var listed = (await CreateAccessService().GetMachineAccessesAsync(Org, project)).Should().ContainSingle().Subject;
        listed.Id.Should().Be(id);
        listed.ObjectId.Should().Be(id);
        listed.AccessKey.Should().Be("***");
        listed.Scopes.Should().Equal(Scopes);
    }

    private static string NewProject() => $"list-{Guid.NewGuid():N}"[..20];

    private CosmosMergedApiKeyHashStore CreateHashStore() => new(
        Context.Services.GetRequiredService<IContainerRepositoryProvider>(),
        Context.Services.GetRequiredService<IOptions<JsonSerializerOptions>>());

    private CosmosAccessService CreateAccessService(IMachineAccessService? machineAccessService = null) => new(
        Context.Services.GetRequiredService<IContainerRepositoryProvider>(),
        Context.Services.GetRequiredService<IOptions<JsonSerializerOptions>>(),
        machineAccessService);

    // Stores the hash first and returns exactly the requested scopes, as the API key service does.
    private sealed class HashStoringMachineAccessService(IApiKeyHashStore hashStore) : IMachineAccessService
    {
        public async Task<MachineAccess> CreateMachineAccessAsync(MachineAccessCreate model)
        {
            var id = Guid.NewGuid().ToString("D");
            var scopes = model.Scopes ?? [];
            await hashStore.StoreAsync(model.Organization, model.Project, id, "hash-1", scopes);

            return new MachineAccess
            {
                Id = id,
                ObjectId = id,
                AccessKey = "2s.raw-key",
                Scopes = scopes,
            };
        }

        public Task<string?> ResetMachineAccessAsync(string objectId, string organization, string project) => throw new NotSupportedException();

        public Task<bool> DeleteMachineAccessAsync(string objectId, string organization, string project) => throw new NotSupportedException();
    }
}
