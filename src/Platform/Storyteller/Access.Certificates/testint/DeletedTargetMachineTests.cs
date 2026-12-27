using System.Security.Cryptography.X509Certificates;
using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Accessing.Model;
using _42.Platform.Storyteller.Deleting;
using _42.Platform.Storyteller.Entities.Access;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace _42.Platform.Storyteller.Access.Certificates.IntegrationTests;

// The machines of a deleted project (spec 2026-12-06, section 6): no new machine or credential, and no renewed certificate
// (refused as an unauthorized machine, so it learns nothing of the deletion and keeps its identity for a restore); after
// the purge (section 7) the machine, which holds its certificate, and the retired certificate records are gone and a
// certificate is refused.
[Collection(IntegrationTestCollection.Name)]
public class DeletedTargetMachineTests(CosmosFixture fixture)
{
    private const string Organization = "testorg";
    private const string OwnerId = "test-owner";

    // The id prefix of the certificate records of before 424-437, which nothing in the product names any more (424-115).
    private const string RetiredRecordIdPrefix = "mcert.";

    private IAccessService Access => fixture.Services.GetRequiredService<IAccessService>();

    private IDeletionService Deletions => fixture.Services.GetRequiredService<IDeletionService>();

    [Fact]
    public async Task Renew_OfAMachineOfADeletedProject_IsRefused_AndIssuesNothing()
    {
        var project = await CreateProjectAsync();
        var (machineId, thumbprint) = await CreateMachineNearExpiryAsync(project);
        await Deletions.DeleteAccessPointAsync($"{Organization}.{project}", AccessCaller.Account(OwnerId), TestContext.Current.CancellationToken);

        var result = await fixture.Services.GetRequiredService<ICertificateRenewalService>().RenewAsync(
            Organization,
            project,
            machineId,
            thumbprint,
            new AccessCaller(AuditActor.Machine(machineId)));

        result.Outcome.ShouldBe(CertificateRenewalOutcome.Refused);
        result.Message.ShouldBe($"Machine access '{machineId}' was refused.");
        result.Pkcs12.ShouldBeNull();
        var stored = await ReadMachineAsync(project, machineId);
        stored.CertificateThumbprint.ShouldBe(thumbprint, "the machine keeps its certificate until the purge");
        stored.LastRenewalAt.ShouldBeNull();
    }

    [Fact]
    public async Task CreateAndReset_InADeletedProject_AreProjectDeleted_BeforeAnyCredentialExists()
    {
        var project = await CreateProjectAsync();
        var existing = await Access.CreateMachineAccessAsync(Model(project), AccessCaller.System);
        await Deletions.DeleteAccessPointAsync($"{Organization}.{project}", AccessCaller.Account(OwnerId), TestContext.Current.CancellationToken);
        var hashBefore = (await fixture.Services.GetRequiredService<IApiKeyHashStore>().GetAsync(Organization, project, existing.Id))?.HashedSecret;

        var create = () => Access.CreateMachineAccessAsync(Model(project), AccessCaller.Account(OwnerId));
        var reset = () => Access.ResetMachineAccessAsync(Organization, project, existing.Id, AccessCaller.Account(OwnerId));

        (await Should.ThrowAsync<TargetDeletedException>(create)).ErrorCode.ShouldBe(ErrorCodes.ProjectDeleted);
        (await Should.ThrowAsync<TargetDeletedException>(reset)).ErrorCode.ShouldBe(ErrorCodes.ProjectDeleted);
        (await Access.GetMachineAccessesAsync(Organization, project)).Select(machine => machine.Id).ShouldBe([existing.Id]);
        (await fixture.Services.GetRequiredService<IApiKeyHashStore>().GetAsync(Organization, project, existing.Id))?.HashedSecret.ShouldBe(hashBefore, "the key was not replaced");
    }

    [Fact]
    public async Task Purge_OfAProject_RemovesItsMachinesAndRetiredCertificateRecords_AndTheCertificateIsRefused()
    {
        var project = await CreateProjectAsync();
        await fixture.Services.GetRequiredService<IMachineAuthenticationPolicyStore>().SetAsync(
            Organization,
            project,
            new MachineAuthenticationPolicy { CredentialKind = MachineCredentialKind.Certificate },
            AccessCaller.System);
        var machine = await Access.CreateMachineAccessAsync(Model(project) with { CredentialKind = MachineCredentialKind.Certificate }, AccessCaller.System);
        using var certificate = X509CertificateLoader.LoadPkcs12(Convert.FromBase64String(machine.Certificate!), machine.CertificatePassword);
        var validator = fixture.Services.GetRequiredService<IClientCertificateValidator>();
        (await validator.ValidateAsync(certificate)).ShouldNotBeNull();
        await CreateRetiredCertificateRecordAsync(project, certificate.Thumbprint);
        (await CountRetiredRecordsAsync(project)).ShouldBe(1);

        var deletion = await Deletions.DeleteAccessPointAsync($"{Organization}.{project}", AccessCaller.Account(OwnerId), TestContext.Current.CancellationToken);

        var job = await PurgeAsync(deletion.DeletionId);

        job.Status.ShouldBe(DeletionStatus.Purged, job.LastError);
        job.Report.Machines.ShouldBe(1);
        (await CountRetiredRecordsAsync(project)).ShouldBe(0);
        (await Access.GetMachineAccessAsync(Organization, project, machine.Id)).ShouldBeNull();
        (await validator.ValidateAsync(certificate)).ShouldBeNull();
    }

    // The machine stage through the platform's router (spec 2026-12-06, section 7): each client-credentials machine's
    // registration at the identity provider is deleted once, at the purge and not at the delete, which keeps them for the
    // restore window.
    [Fact]
    public async Task Purge_OfAProject_DeletesTheRegistrationOfEachClientCredentialsMachine()
    {
        var project = await CreateProjectAsync();
        var identityProvider = fixture.Services.GetRequiredService<RecordingIdentityProviderMachineAccessService>();
        await fixture.Services.GetRequiredService<IMachineAuthenticationPolicyStore>().SetAsync(
            Organization,
            project,
            new MachineAuthenticationPolicy { CredentialKind = MachineCredentialKind.ClientCredentials },
            AccessCaller.System);
        var machines = new[]
        {
            await Access.CreateMachineAccessAsync(Model(project) with { CredentialKind = MachineCredentialKind.ClientCredentials }, AccessCaller.System),
            await Access.CreateMachineAccessAsync(Model(project) with { CredentialKind = MachineCredentialKind.ClientCredentials }, AccessCaller.System),
        };
        machines.ShouldAllBe(machine => machine.CredentialKind == MachineCredentialKind.ClientCredentials);

        var deletion = await Deletions.DeleteAccessPointAsync($"{Organization}.{project}", AccessCaller.Account(OwnerId), TestContext.Current.CancellationToken);
        identityProvider.Calls.ShouldNotContain(call => machines.Any(machine => call == $"delete:{machine.ObjectId}"), "a deleted project keeps its registrations until the purge");

        var job = await PurgeAsync(deletion.DeletionId);

        job.Status.ShouldBe(DeletionStatus.Purged, job.LastError);
        job.Report.Machines.ShouldBe(2);

        foreach (var machine in machines)
        {
            identityProvider.Calls.Count(call => call == $"delete:{machine.ObjectId}").ShouldBe(1);
            (await Access.VerifyAccessForMachineAsync(Organization, project, machine.Id)).ShouldBeFalse();
        }
    }

    private static MachineAccessCreate Model(string project) => new()
    {
        Organization = Organization,
        Project = project,
        Scopes = [MachineScope.AnnotationRead],
        CredentialKind = MachineCredentialKind.ApiKey,
    };

    private async Task<string> CreateProjectAsync()
    {
        var project = $"del-{Guid.NewGuid():N}"[..14];
        await Access.CreateAccessPointAsync(
            new AccessPointCreate { Organization = Organization, Project = project, OwnerId = OwnerId },
            AccessCaller.System);
        return project;
    }

    // A machine whose certificate is within the renewal window, written as the renewal tests write it.
    private async Task<(string MachineId, string Thumbprint)> CreateMachineNearExpiryAsync(string project)
    {
        var authority = fixture.Services.GetRequiredService<IClientCertificateAuthority>();
        var machineId = Guid.NewGuid().ToString("D");
        var issued = await authority.IssueCertificateAsync(Organization, project, machineId, 30);
        var repository = fixture.Services.GetRequiredService<IContainerRepositoryProvider>().GetOrganizationContainer(Organization);
        var partitionKeyValue = $"{project}.access";

        await repository.Container.UpsertItemAsync(
            new MachineAccessEntity
            {
                PartitionKey = partitionKeyValue,
                Organization = Organization,
                Id = machineId,
                ObjectId = machineId,
                AccessKey = "***",
                Scopes = [MachineScope.AnnotationRead],
                CredentialKind = MachineCredentialKind.Certificate,
                CertificateThumbprint = issued.Thumbprint,
                CertificateSerialNumber = issued.SerialNumber,
                NotBefore = DateTimeOffset.UtcNow.AddDays(-15),
                NotAfter = DateTimeOffset.UtcNow.AddDays(15),
            },
            repository.Key(partitionKeyValue));

        return (machineId, issued.Thumbprint);
    }

    // A certificate record of before 424-437: nothing writes them any more, and they stay until their ttl.
    private async Task CreateRetiredCertificateRecordAsync(string project, string thumbprint)
    {
        var repository = fixture.Services.GetRequiredService<IContainerRepositoryProvider>().GetOrganizationContainer(Organization);
        await repository.Container.CreateItemAsync(
            new Dictionary<string, object>
            {
                ["id"] = $"{RetiredRecordIdPrefix}{thumbprint}",
                ["Organization"] = Organization,
                ["PartitionKey"] = $"{project}.access",
                ["Thumbprint"] = thumbprint,
            },
            repository.Key($"{project}.access"),
            cancellationToken: TestContext.Current.CancellationToken);
    }

    private async Task<int> CountRetiredRecordsAsync(string project)
    {
        var repository = fixture.Services.GetRequiredService<IContainerRepositoryProvider>().GetOrganizationContainer(Organization);
        var query = new QueryDefinition("SELECT VALUE COUNT(1) FROM c WHERE STARTSWITH(c.id, @prefix)")
            .WithParameter("@prefix", RetiredRecordIdPrefix);
        using var iterator = repository.Container.GetItemQueryIterator<int>(query, requestOptions: repository.QueryOptions($"{project}.access"));
        var count = 0;

        while (iterator.HasMoreResults)
        {
            count += (await iterator.ReadNextAsync(TestContext.Current.CancellationToken)).Sum();
        }

        return count;
    }

    // Runs the deployment's worker on a clock past the restore window, on the test's job only, and reads the job after it.
    private async Task<DeletionEntity> PurgeAsync(string deletionId)
    {
        await SetAsideOtherJobsAsync(deletionId);
        var worker = ActivatorUtilities.CreateInstance<DeletionWorker>(
            fixture.Services,
            new ShiftedClock(TimeSpan.FromDays(15)),
            Options.Create(new DeletionOptions { MaxRequestUnitsPerSecond = DeletionOptions.MaxMaxRequestUnitsPerSecond }));
        await worker.RunAsync(DeletionTiming.Slice, TestContext.Current.CancellationToken);

        var job = await fixture.Services.GetRequiredService<IContainerRepositoryProvider>().GetCore().Container.ReadItemAsync<DeletionEntity>(
            DeletionEntity.GetId(deletionId),
            new PartitionKey(AccessPointEntity.Partition),
            cancellationToken: TestContext.Current.CancellationToken);
        return job.Resource;
    }

    // The worker of a test works on its own job only: the open jobs of earlier tests are deleted.
    private async Task SetAsideOtherJobsAsync(string deletionId)
    {
        var core = fixture.Services.GetRequiredService<IContainerRepositoryProvider>().GetCore().Container;
        var query = new QueryDefinition(
            "SELECT VALUE c.DeletionId FROM c WHERE STARTSWITH(c.id, 'del.') AND IS_DEFINED(c.DeletionId) AND c.Status IN ('Pending', 'Purging', 'Failed')");
        using var iterator = core.GetItemQueryIterator<string>(query, requestOptions: new QueryRequestOptions { PartitionKey = new PartitionKey(AccessPointEntity.Partition) });

        while (iterator.HasMoreResults)
        {
            foreach (var other in (await iterator.ReadNextAsync(TestContext.Current.CancellationToken)).Where(id => id != deletionId))
            {
                using var response = await core.DeleteItemStreamAsync(DeletionEntity.GetId(other), new PartitionKey(AccessPointEntity.Partition), cancellationToken: TestContext.Current.CancellationToken);
            }
        }
    }

    private async Task<MachineAccessEntity> ReadMachineAsync(string project, string machineId)
    {
        var repository = fixture.Services.GetRequiredService<IContainerRepositoryProvider>().GetOrganizationContainer(Organization);
        var response = await repository.Container.ReadItemAsync<MachineAccessEntity>(machineId, repository.Key($"{project}.access"));
        return response.Resource;
    }

    // The system's clock moved ahead by an offset, so the jobs of deletions made now are due.
    private sealed class ShiftedClock(TimeSpan offset) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + offset;
    }
}
