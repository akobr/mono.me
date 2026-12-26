using System.Security.Cryptography.X509Certificates;
using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Accessing.Model;
using _42.Platform.Storyteller.Entities.Access;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.DependencyInjection;

namespace _42.Platform.Storyteller.Access.Certificates.IntegrationTests;

/// <summary>
/// A renewed certificate signs in, through the validator of the mTLS sign-in and real storage (424-437). The machines are
/// created by the access service and renewed by the renewal service, as the API does it: a machine written by hand hides
/// a copy that the renewal forgets.
/// </summary>
[Collection(IntegrationTestCollection.Name)]
public class RenewedCertificateTests(CosmosFixture fixture)
{
    private const string Organization = "testorg";
    private const string Project = "renewedproj";
    private const string AnnotationKey = "sbt.north";

    private static readonly MachineScope[] Granted = [MachineScope.AnnotationRead, MachineScope.ConfigurationRead];

    // Before the fix the validator read a copy that the renewal never wrote: the new certificate was refused.
    [Theory]
    [InlineData(MachineCredentialKind.Certificate)]
    [InlineData(MachineCredentialKind.CertificateAndApiKey)]
    public async Task Renew_BothCertificatesSignIn_WithWhatTheMachineHas(MachineCredentialKind kind)
    {
        var machine = await CreateMachineAsync(kind);
        using var original = Load(machine.Certificate!, machine.CertificatePassword);

        // The sign-in before the renewal, so whatever an instance remembers of the machine is warm.
        ShouldBeOf(await ValidateAsync(fixture.Services, original), machine, kind, original);

        using var renewed = await RenewAsync(machine);

        renewed.Thumbprint.ShouldNotBe(original.Thumbprint);
        ShouldBeOf(await ValidateAsync(fixture.Services, renewed), machine, kind, renewed);

        // The replaced one works on during the overlap, so its holders have time to change.
        ShouldBeOf(await ValidateAsync(fixture.Services, original), machine, kind, original);
    }

    // The API runs in more instances, and the next request goes to any of them. The other one knows the machine from
    // before the renewal and before the delete.
    [Theory]
    [InlineData(MachineCredentialKind.Certificate)]
    [InlineData(MachineCredentialKind.CertificateAndApiKey)]
    public async Task RenewAndDelete_CountOnAnotherInstanceAtOnce(MachineCredentialKind kind)
    {
        await using var other = fixture.CreateInstance();
        var machine = await CreateMachineAsync(kind);
        using var original = Load(machine.Certificate!, machine.CertificatePassword);
        ShouldBeOf(await ValidateAsync(other, original), machine, kind, original);

        using var renewed = await RenewAsync(machine);

        ShouldBeOf(await ValidateAsync(other, renewed), machine, kind, renewed);

        (await fixture.Services.GetRequiredService<IAccessService>().DeleteMachineAccessAsync(Organization, Project, machine.Id, AccessCaller.System)).ShouldBeTrue();

        foreach (var services in new[] { other, fixture.Services })
        {
            (await ValidateAsync(services, renewed)).ShouldBeNull();
            (await ValidateAsync(services, original)).ShouldBeNull();
        }
    }

    // These certificates are in the renewal window from the start, so a daily renewal asks again the next day. The first
    // certificate keeps the overlap that its holders were promised.
    [Fact]
    public async Task ASecondRenewalDuringTheOverlap_IsRefused_AndTheFirstCertificateWorksOn()
    {
        const MachineCredentialKind kind = MachineCredentialKind.Certificate;
        var machine = await CreateMachineAsync(kind);
        using var original = Load(machine.Certificate!, machine.CertificatePassword);
        using var renewed = await RenewAsync(machine);

        var again = await fixture.Services.GetRequiredService<ICertificateRenewalService>()
            .RenewAsync(Organization, Project, machine.Id, renewed.Thumbprint, new AccessCaller(AuditActor.Machine(machine.Id)));

        again.Outcome.ShouldBe(CertificateRenewalOutcome.NotInRenewalWindow);
        ShouldBeOf(await ValidateAsync(fixture.Services, original), machine, kind, original);
        ShouldBeOf(await ValidateAsync(fixture.Services, renewed), machine, kind, renewed);
    }

    // Before the fix the replaced certificate worked until its own expiry, long after the overlap.
    [Fact]
    public async Task TheReplacedCertificate_IsRefusedAfterTheOverlap_WhileTheRenewedOneWorks()
    {
        const MachineCredentialKind kind = MachineCredentialKind.Certificate;
        var machine = await CreateMachineAsync(kind);
        using var original = Load(machine.Certificate!, machine.CertificatePassword);
        using var renewed = await RenewAsync(machine);

        var document = await ReadAsync(machine.Id);
        document.PreviousThumbprint.ShouldBe(original.Thumbprint);
        document.PreviousValidUntil.ShouldNotBeNull().ShouldBe(DateTimeOffset.UtcNow.AddDays(7), TimeSpan.FromMinutes(5));

        await PatchAsync(machine.Id, PatchOperation.Set($"/{nameof(MachineAccessEntity.PreviousValidUntil)}", DateTimeOffset.UtcNow.AddMinutes(-1)));

        (await ValidateAsync(fixture.Services, original)).ShouldBeNull();
        ShouldBeOf(await ValidateAsync(fixture.Services, renewed), machine, kind, renewed);
    }

    // The machine document holds the whole certificate from the start, and a renewal replaces all of it.
    [Fact]
    public async Task TheMachineDocument_DescribesTheCurrentCertificate()
    {
        var machine = await CreateMachineAsync(MachineCredentialKind.Certificate);
        using var original = Load(machine.Certificate!, machine.CertificatePassword);
        ShouldDescribe(await ReadAsync(machine.Id), original);

        using var renewed = await RenewAsync(machine);

        ShouldDescribe(await ReadAsync(machine.Id), renewed);
    }

    // The scopes are read with the certificate, so a certificate never keeps what its machine lost.
    [Fact]
    public async Task AChangeOfTheMachine_CountsOnTheNextSignIn()
    {
        var machine = await CreateMachineAsync(MachineCredentialKind.Certificate);
        using var certificate = Load(machine.Certificate!, machine.CertificatePassword);
        (await ValidateAsync(fixture.Services, certificate)).ShouldNotBeNull().Scopes.ShouldBe(Granted);

        await PatchAsync(machine.Id, PatchOperation.Set($"/{nameof(MachineAccessEntity.Scopes)}", new List<MachineScope> { MachineScope.AnnotationRead }));

        (await ValidateAsync(fixture.Services, certificate)).ShouldNotBeNull().Scopes.ShouldBe([MachineScope.AnnotationRead]);

        await PatchAsync(machine.Id, PatchOperation.Set($"/{nameof(MachineAccessEntity.IsRevoked)}", true));

        (await ValidateAsync(fixture.Services, certificate)).ShouldBeNull();
    }

    private static void ShouldDescribe(MachineAccessEntity machine, X509Certificate2 certificate)
    {
        machine.CertificateThumbprint.ShouldBe(certificate.Thumbprint);
        machine.CertificateSerialNumber.ShouldNotBeNull().TrimStart('0').ShouldBe(certificate.SerialNumber.TrimStart('0'));

        // A certificate keeps whole seconds.
        machine.NotBefore.ShouldNotBeNull().ShouldBe(certificate.NotBefore, TimeSpan.FromSeconds(1));
        machine.NotAfter.ShouldNotBeNull().ShouldBe(certificate.NotAfter, TimeSpan.FromSeconds(1));
    }

    private static void ShouldBeOf(ClientCertificateValidationResult? result, MachineAccess machine, MachineCredentialKind kind, X509Certificate2 certificate)
    {
        result.ShouldNotBeNull();
        result.Organization.ShouldBe(Organization);
        result.Project.ShouldBe(Project);
        result.MachineAccessId.ShouldBe(machine.Id);
        result.Thumbprint.ShouldBe(certificate.Thumbprint);
        result.Scopes.ShouldBe(Granted);
        result.AnnotationKey.ShouldBe(AnnotationKey);
        result.CredentialKind.ShouldBe(kind);
    }

    private static X509Certificate2 Load(string pkcs12, string? password)
    {
        return X509CertificateLoader.LoadPkcs12(Convert.FromBase64String(pkcs12), password);
    }

    private static Task<ClientCertificateValidationResult?> ValidateAsync(IServiceProvider services, X509Certificate2 certificate)
    {
        return services.GetRequiredService<IClientCertificateValidator>().ValidateAsync(certificate);
    }

    private OrganizationContainer Repository()
    {
        return fixture.Services.GetRequiredService<IContainerRepositoryProvider>().GetOrganizationContainer(Organization);
    }

    private async Task<MachineAccessEntity> ReadAsync(string machineId)
    {
        var repository = Repository();
        return (await repository.Container.ReadItemAsync<MachineAccessEntity>(machineId, repository.Key($"{Project}.access"))).Resource;
    }

    private async Task PatchAsync(string machineId, PatchOperation operation)
    {
        var repository = Repository();
        await repository.Container.PatchItemAsync<MachineAccessEntity>(machineId, repository.Key($"{Project}.access"), [operation]);
    }

    // A renewal by the machine's current certificate; the certificate it returns.
    private async Task<X509Certificate2> RenewAsync(MachineAccess machine)
    {
        var result = await fixture.Services.GetRequiredService<ICertificateRenewalService>()
            .RenewAsync(Organization, Project, machine.Id, machine.CertificateThumbprint!, new AccessCaller(AuditActor.Machine(machine.Id)));

        result.Outcome.ShouldBe(CertificateRenewalOutcome.Success);
        return X509CertificateLoader.LoadPkcs12(result.Pkcs12!, result.Password);
    }

    // A machine of the kind, whose certificate is in the renewal window (30 days) from the start.
    private async Task<MachineAccess> CreateMachineAsync(MachineCredentialKind kind)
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
                EnabledCredentialKinds = [MachineCredentialKind.Certificate, MachineCredentialKind.CertificateAndApiKey],
            },
            AccessCaller.System);

        return await accessService.CreateMachineAccessAsync(
            new MachineAccessCreate
            {
                Organization = Organization,
                Project = Project,
                Scopes = Granted,
                AnnotationKey = AnnotationKey,
                CredentialKind = kind,
                CertificateLifetimeDays = 25,
            },
            AccessCaller.System);
    }
}
