using System.Net;
using System.Security.Cryptography.X509Certificates;
using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Accessing.Model;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.DependencyInjection;

namespace _42.Platform.Storyteller.Access.Certificates.IntegrationTests;

/// <summary>
/// A delete whose certificate could not be revoked, against real storage: the certificate still works, so the machine
/// must stay, for the delete to be repeated. A machine without a certificate of its own never needs the revocation.
/// </summary>
[Collection(IntegrationTestCollection.Name)]
public class MachineRevocationTests(CosmosFixture fixture)
{
    private const string Organization = "testorg";
    private const string Project = "revokemachines";

    private static readonly AccessCaller Admin = AccessCaller.Account("admin-1", "Ada Admin") with { CorrelationId = "invocation-revocation" };

    [Theory]
    [InlineData(MachineCredentialKind.Certificate)]
    [InlineData(MachineCredentialKind.CertificateAndApiKey)]
    public async Task Delete_WhoseRevocationFails_KeepsTheMachine_AndTheRepeatedDeleteEndsTheCertificate(MachineCredentialKind kind)
    {
        await PrepareAsync();
        var certificateStore = new FailingCertificateStore(fixture.Services.GetRequiredService<IClientCertificateStore>());
        await using var instance = CreateInstance(certificateStore);
        var accessService = instance.GetRequiredService<IAccessService>();
        var machine = await accessService.CreateMachineAccessAsync(Model(kind), Admin);
        using var certificate = X509CertificateLoader.LoadPkcs12(Convert.FromBase64String(machine.Certificate!), machine.CertificatePassword);

        var exception = await Should.ThrowAsync<CosmosException>(() => accessService.DeleteMachineAccessAsync(Organization, Project, machine.Id, Admin));

        exception.ShouldBeSameAs(certificateStore.Failure);
        (await ValidateOnAnotherInstanceAsync(certificate)).ShouldNotBeNull();
        (await accessService.GetMachineAccessesAsync(Organization, Project)).ShouldContain(listed => listed.Id == machine.Id);
        (await ActionsAsync(machine.Id)).ShouldBe([AccessAuditAction.MachineCreated]);

        if (kind == MachineCredentialKind.CertificateAndApiKey)
        {
            // Its key went first, so the machine that stays can no longer sign in.
            (await instance.GetRequiredService<IApiKeyValidator>().ValidateAsync(machine.AccessKey)).ShouldBeNull();
        }

        certificateStore.Failure = null;
        (await accessService.DeleteMachineAccessAsync(Organization, Project, machine.Id, Admin)).ShouldBeTrue();

        (await ValidateOnAnotherInstanceAsync(certificate)).ShouldBeNull();
        (await accessService.GetMachineAccessAsync(Organization, Project, machine.Id)).ShouldBeNull();

        // A third delete finds no machine, so it records nothing either.
        (await accessService.DeleteMachineAccessAsync(Organization, Project, machine.Id, Admin)).ShouldBeFalse();
        (await ActionsAsync(machine.Id)).ShouldBe([AccessAuditAction.MachineCreated, AccessAuditAction.MachineDeleted]);
    }

    [Theory]
    [InlineData(MachineCredentialKind.ApiKey, false)]
    [InlineData(MachineCredentialKind.CertificateAndApiKey, true)]
    public async Task Delete_OfAMachineWithoutItsOwnCertificate_DoesNotNeedTheRevocation(MachineCredentialKind kind, bool useSharedCertificate)
    {
        await PrepareAsync();
        var certificateStore = new FailingCertificateStore(fixture.Services.GetRequiredService<IClientCertificateStore>());
        await using var instance = CreateInstance(certificateStore);
        var accessService = instance.GetRequiredService<IAccessService>();
        var machine = await accessService.CreateMachineAccessAsync(Model(kind) with { UseSharedCertificate = useSharedCertificate }, Admin);

        (await accessService.DeleteMachineAccessAsync(Organization, Project, machine.Id, Admin)).ShouldBeTrue();

        certificateStore.Revocations.ShouldBe(0);
        (await accessService.GetMachineAccessAsync(Organization, Project, machine.Id)).ShouldBeNull();
        (await ActionsAsync(machine.Id)).ShouldBe([AccessAuditAction.MachineCreated, AccessAuditAction.MachineDeleted]);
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

    private ServiceProvider CreateInstance(IClientCertificateStore certificateStore)
    {
        return AnotherInstance.Create(fixture, services => services.AddSingleton(certificateStore));
    }

    private async Task<ClientCertificateValidationResult?> ValidateOnAnotherInstanceAsync(X509Certificate2 certificate)
    {
        await using var instance = AnotherInstance.Create(fixture);
        return await instance.GetRequiredService<IClientCertificateValidator>().ValidateAsync(certificate);
    }

    // What the machine's access audit records say, oldest first.
    private async Task<IEnumerable<AccessAuditAction>> ActionsAsync(string machineId)
    {
        return (await StoredAccessAudit.ReadMachineAsync(fixture.Services, Organization, Project, machineId)).Select(stored => stored.Record.Action);
    }

    // A project that enables the kinds with a key or a certificate.
    private async Task PrepareAsync()
    {
        try
        {
            await fixture.Services.GetRequiredService<IAccessService>().CreateAccessPointAsync(
                new AccessPointCreate { Organization = Organization, Project = Project, OwnerId = "test-owner" },
                AccessCaller.System);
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
    }

    // The real store, whose revocation fails, as in an outage of Cosmos DB, until the failure is taken away.
    private sealed class FailingCertificateStore(IClientCertificateStore inner) : IClientCertificateStore
    {
        public CosmosException? Failure { get; set; } = new("Service unavailable", HttpStatusCode.ServiceUnavailable, 0, "activity-1", 0);

        public int Revocations { get; private set; }

        public Task<CertificateRecord?> GetByMachineAccessIdAsync(string organization, string project, string machineAccessId)
        {
            return inner.GetByMachineAccessIdAsync(organization, project, machineAccessId);
        }

        public Task<CertificateRecord?> GetByThumbprintAsync(string organization, string project, string thumbprint)
        {
            return inner.GetByThumbprintAsync(organization, project, thumbprint);
        }

        public Task StoreAsync(string organization, string project, CertificateRecord record)
        {
            return inner.StoreAsync(organization, project, record);
        }

        public Task RevokeAsync(string organization, string project, string machineAccessId)
        {
            Revocations++;
            return Failure is null ? inner.RevokeAsync(organization, project, machineAccessId) : Task.FromException(Failure);
        }
    }
}
