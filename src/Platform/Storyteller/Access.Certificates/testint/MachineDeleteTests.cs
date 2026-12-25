using System.Security.Cryptography.X509Certificates;
using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Accessing.Model;
using Microsoft.Extensions.DependencyInjection;

namespace _42.Platform.Storyteller.Access.Certificates.IntegrationTests;

/// <summary>
/// What the delete of a machine means, against real storage: none of its credentials works any more, on the instance that
/// deleted it and on one that has nothing cached (an instance with a cached certificate has up to five minutes); a delete
/// that could not remove a credential keeps the machine and records nothing, so it can be repeated; and what the machine
/// shared with others stays. It says nothing about how a certificate is refused.
/// </summary>
[Collection(IntegrationTestCollection.Name)]
public class MachineDeleteTests(CosmosFixture fixture)
{
    private const string Organization = "testorg";
    private const string Project = "deletemachines";

    private static readonly AccessCaller Admin = AccessCaller.Account("admin-1", "Ada Admin") with { CorrelationId = "invocation-delete" };

    [Theory]
    [InlineData(MachineCredentialKind.Certificate)]
    [InlineData(MachineCredentialKind.CertificateAndApiKey)]
    public async Task Delete_OfAMachineWithItsOwnCertificate_EndsTheCertificate(MachineCredentialKind kind)
    {
        var accessService = await PrepareAsync();
        var machine = await accessService.CreateMachineAccessAsync(Model(kind), Admin);
        using var certificate = Load(machine.Certificate, machine.CertificatePassword);

        // It works before the delete, also on a new instance, so what refuses it afterwards is the delete.
        (await ValidateAsync(fixture.Services, certificate)).ShouldNotBeNull().MachineAccessId.ShouldBe(machine.Id);
        (await ValidateOnAnotherInstanceAsync(certificate)).ShouldNotBeNull().MachineAccessId.ShouldBe(machine.Id);

        (await accessService.DeleteMachineAccessAsync(Organization, Project, machine.Id, Admin)).ShouldBeTrue();

        // The instance that deleted it does not wait for its cache.
        (await ValidateAsync(fixture.Services, certificate)).ShouldBeNull();
        (await ValidateOnAnotherInstanceAsync(certificate)).ShouldBeNull();
        (await accessService.VerifyAccessForMachineAsync(Organization, Project, machine.Id)).ShouldBeFalse();

        if (kind == MachineCredentialKind.CertificateAndApiKey)
        {
            (await fixture.Services.GetRequiredService<IApiKeyValidator>().ValidateAsync(machine.AccessKey)).ShouldBeNull();
        }
    }

    [Theory]
    [InlineData(MachineCredentialKind.ApiKey)]
    [InlineData(MachineCredentialKind.CertificateAndApiKey)]
    public async Task Delete_WhoseKeyCouldNotBeRemoved_KeepsTheMachine_AndTheRepeatedDeleteFinishes(MachineCredentialKind kind)
    {
        await PrepareAsync();
        var hashStore = new FailingHashStore(fixture.Services.GetRequiredService<IApiKeyHashStore>());
        await using var instance = AnotherInstance.Create(fixture, services => services.AddSingleton<IApiKeyHashStore>(hashStore));
        var accessService = instance.GetRequiredService<IAccessService>();
        var machine = await accessService.CreateMachineAccessAsync(Model(kind), Admin);

        await Should.ThrowAsync<TimeoutException>(() => accessService.DeleteMachineAccessAsync(Organization, Project, machine.Id, Admin));

        (await accessService.GetMachineAccessesAsync(Organization, Project)).ShouldContain(listed => listed.Id == machine.Id);
        (await ActionsAsync(machine.Id)).ShouldBe([AccessAuditAction.MachineCreated]);

        hashStore.Failure = null;
        (await accessService.DeleteMachineAccessAsync(Organization, Project, machine.Id, Admin)).ShouldBeTrue();

        (await accessService.GetMachineAccessAsync(Organization, Project, machine.Id)).ShouldBeNull();
        (await ActionsAsync(machine.Id)).ShouldBe([AccessAuditAction.MachineCreated, AccessAuditAction.MachineDeleted]);
    }

    [Fact]
    public async Task Delete_OfAMachineOnASharedCertificate_LeavesTheCertificateToTheOthers()
    {
        var accessService = await PrepareAsync();
        var shared = await fixture.Services.GetRequiredService<SharedCertificateService>().IssueAsync(Organization, Project, "gateway", 365, Admin);
        using var certificate = Load(shared.Certificate, shared.CertificatePassword);
        var model = Model(MachineCredentialKind.CertificateAndApiKey) with { UseSharedCertificate = true };
        var machine = await accessService.CreateMachineAccessAsync(model, Admin);
        var other = await accessService.CreateMachineAccessAsync(model, Admin);

        (await accessService.DeleteMachineAccessAsync(Organization, Project, machine.Id, Admin)).ShouldBeTrue();

        (await ValidateOnAnotherInstanceAsync(certificate)).ShouldNotBeNull().Kind.ShouldBe(ClientCertificateKind.Shared);
        var apiKeys = fixture.Services.GetRequiredService<IApiKeyValidator>();
        (await apiKeys.ValidateAsync(machine.AccessKey)).ShouldBeNull();
        (await apiKeys.ValidateAsync(other.AccessKey)).ShouldNotBeNull();
    }

    private static MachineAccessCreate Model(MachineCredentialKind kind)
    {
        return new MachineAccessCreate
        {
            Organization = Organization,
            Project = Project,
            Scopes = [MachineScope.AnnotationRead, MachineScope.ConfigurationRead],
            CredentialKind = kind,
        };
    }

    private static X509Certificate2 Load(string? certificate, string? password)
    {
        return X509CertificateLoader.LoadPkcs12(Convert.FromBase64String(certificate.ShouldNotBeNull()), password);
    }

    private static Task<ClientCertificateValidationResult?> ValidateAsync(IServiceProvider services, X509Certificate2 certificate)
    {
        return services.GetRequiredService<IClientCertificateValidator>().ValidateAsync(certificate);
    }

    private async Task<ClientCertificateValidationResult?> ValidateOnAnotherInstanceAsync(X509Certificate2 certificate)
    {
        await using var instance = AnotherInstance.Create(fixture);
        return await ValidateAsync(instance, certificate);
    }

    // What the machine's access audit records say, oldest first.
    private async Task<IEnumerable<AccessAuditAction>> ActionsAsync(string machineId)
    {
        return (await StoredAccessAudit.ReadMachineAsync(fixture.Services, Organization, Project, machineId)).Select(stored => stored.Record.Action);
    }

    // A project that enables the kinds with a key or a certificate.
    private async Task<IAccessService> PrepareAsync()
    {
        var accessService = fixture.Services.GetRequiredService<IAccessService>();

        try
        {
            await accessService.CreateAccessPointAsync(new AccessPointCreate { Organization = Organization, Project = Project, OwnerId = "test-owner" }, AccessCaller.System);
        }
        catch (ConflictException)
        {
            // Already exists.
        }

        await fixture.Services.GetRequiredService<IMachineAuthenticationPolicyStore>().SetAsync(
            Organization,
            Project,
            new MachineAuthenticationPolicy
            {
                EnabledCredentialKinds = [MachineCredentialKind.ApiKey, MachineCredentialKind.Certificate, MachineCredentialKind.CertificateAndApiKey],
                CredentialKind = MachineCredentialKind.ApiKey,
            },
            AccessCaller.System);

        return accessService;
    }

    // The real store, whose delete fails until the failure is taken away.
    private sealed class FailingHashStore(IApiKeyHashStore inner) : IApiKeyHashStore
    {
        public Exception? Failure { get; set; } = new TimeoutException("The key store did not answer.");

        public Task StoreAsync(string organization, string project, string machineAccessId, string hashedSecret, IReadOnlyList<MachineScope> scopes)
        {
            return inner.StoreAsync(organization, project, machineAccessId, hashedSecret, scopes);
        }

        public Task<bool> ReplaceAsync(string organization, string project, string machineAccessId, string currentHashedSecret, string newHashedSecret)
        {
            return inner.ReplaceAsync(organization, project, machineAccessId, currentHashedSecret, newHashedSecret);
        }

        public Task<ApiKeyHashEntry?> GetAsync(string organization, string project, string machineAccessId)
        {
            return inner.GetAsync(organization, project, machineAccessId);
        }

        public Task<bool> DeleteAsync(string organization, string project, string machineAccessId)
        {
            return Failure is null ? inner.DeleteAsync(organization, project, machineAccessId) : Task.FromException<bool>(Failure);
        }
    }
}
