using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Accessing.Model;
using _42.Platform.Storyteller.Entities.Access;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.DependencyInjection;

namespace _42.Platform.Storyteller.Access.Certificates.IntegrationTests;

/// <summary>
/// The machine list of a project with everything else its partition holds (424-115): a certificate record (mcert.) for
/// every machine with a certificate of its own, the shared certificates (scr.) and the access audit records (aca.) of
/// both, all written by the real services. Only the machines are listed.
/// </summary>
[Collection(IntegrationTestCollection.Name)]
public class MachineListTests(CosmosFixture fixture)
{
    private const string Organization = "testorg";

    // The id prefix of the shared certificates, private to CosmosSharedCertificateStore.
    private const string SharedCertificatePrefix = "scr.";

    private static readonly MachineScope[] ReadScopes = [MachineScope.AnnotationRead, MachineScope.ConfigurationRead];

    [Fact]
    public async Task GetMachineAccesses_WithCertificatesAndRecordsInThePartition_ListsOnlyTheMachines()
    {
        // a project of its own per run, so the list holds only what this test creates
        var project = $"list-{Guid.NewGuid():N}"[..13];
        var accessService = fixture.Services.GetRequiredService<IAccessService>();
        await accessService.CreateAccessPointAsync(
            new AccessPointCreate { Organization = Organization, Project = project, OwnerId = "test-owner" },
            AccessCaller.System);
        await fixture.Services.GetRequiredService<IMachineAuthenticationPolicyStore>().SetAsync(
            Organization,
            project,
            new MachineAuthenticationPolicy
            {
                EnabledCredentialKinds = [MachineCredentialKind.ApiKey, MachineCredentialKind.Certificate, MachineCredentialKind.CertificateAndApiKey],
                CredentialKind = MachineCredentialKind.ApiKey,
            },
            AccessCaller.System);

        var apiKey = await CreateMachineAsync(accessService, project, MachineCredentialKind.ApiKey);
        var certificate = await CreateMachineAsync(accessService, project, MachineCredentialKind.Certificate);
        var certificateAndApiKey = await CreateMachineAsync(accessService, project, MachineCredentialKind.CertificateAndApiKey);
        var onSharedCertificate = await CreateMachineAsync(accessService, project, MachineCredentialKind.CertificateAndApiKey, useSharedCertificate: true);
        var shared = await fixture.Services.GetRequiredService<SharedCertificateService>()
            .IssueAsync(Organization, project, "edge", 365, AccessCaller.System);

        // The partition holds what the issue is about: the certificate records of the two machines with a certificate of
        // their own, the shared certificate, and the records of the four creations and of the issue.
        var stored = await ReadIdsAsync(project);
        stored.Where(id => id.StartsWith(MachineCertificateEntity.IdPrefix, StringComparison.Ordinal)).ShouldBe(
            [MachineCertificateEntity.GetId(certificate.CertificateThumbprint!), MachineCertificateEntity.GetId(certificateAndApiKey.CertificateThumbprint!)],
            ignoreOrder: true);
        stored.Where(id => id.StartsWith(SharedCertificatePrefix, StringComparison.Ordinal)).ShouldHaveSingleItem()
            .ShouldBe($"{SharedCertificatePrefix}{shared.Thumbprint}", StringCompareShould.IgnoreCase);
        stored.Count(id => id.StartsWith(AccessAuditEntity.IdPrefix, StringComparison.Ordinal)).ShouldBe(5);

        var listed = (await accessService.GetMachineAccessesAsync(Organization, project)).ToList();

        listed.Select(machine => (machine.Id, machine.CredentialKind, machine.UsesSharedCertificate)).ShouldBe(
            [
                (apiKey.Id, MachineCredentialKind.ApiKey, false),
                (certificate.Id, MachineCredentialKind.Certificate, false),
                (certificateAndApiKey.Id, MachineCredentialKind.CertificateAndApiKey, false),
                (onSharedCertificate.Id, MachineCredentialKind.CertificateAndApiKey, true),
            ],
            ignoreOrder: true);
        listed.ShouldAllBe(machine => !string.IsNullOrEmpty(machine.ObjectId) && machine.Scopes.Count > 0);
        stored.Except(listed.Select(machine => machine.Id)).ShouldAllBe(id =>
            id.StartsWith(MachineCertificateEntity.IdPrefix, StringComparison.Ordinal)
            || id.StartsWith(SharedCertificatePrefix, StringComparison.Ordinal)
            || id.StartsWith(AccessAuditEntity.IdPrefix, StringComparison.Ordinal));
    }

    // The machine as stored, with its kind and the thumbprint of its own certificate.
    private static async Task<MachineAccess> CreateMachineAsync(
        IAccessService accessService,
        string project,
        MachineCredentialKind kind,
        bool useSharedCertificate = false)
    {
        var created = await accessService.CreateMachineAccessAsync(
            new MachineAccessCreate
            {
                Organization = Organization,
                Project = project,
                Scopes = ReadScopes,
                CredentialKind = kind,
                UseSharedCertificate = useSharedCertificate,
            },
            AccessCaller.System);

        return (await accessService.GetMachineAccessAsync(Organization, project, created.Id)).ShouldNotBeNull();
    }

    // Every id of the partition, whatever the kind of its document.
    private async Task<List<string>> ReadIdsAsync(string project)
    {
        var repository = fixture.Services.GetRequiredService<IContainerRepositoryProvider>().GetOrganizationContainer(Organization);
        using var iterator = repository.Container.GetItemQueryIterator<string>(
            new QueryDefinition("SELECT VALUE c.id FROM c"),
            requestOptions: repository.QueryOptions($"{project}.access"));

        var ids = new List<string>();

        while (iterator.HasMoreResults)
        {
            ids.AddRange(await iterator.ReadNextAsync());
        }

        return ids;
    }
}
