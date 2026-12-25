#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text.Json;
using System.Threading.Tasks;
using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Accessing.Model;
using _42.Platform.Storyteller.Entities.Access;
using FluentAssertions;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace _42.Platform.Storyteller.Backend.CosmosDb.UnitTests;

// A renewal writes the machine document and its access audit record in one batch, over the version it read. A write that
// lands in between decides on the next read: the renewal goes on over a change of another field, and never over another
// renewal or a delete.
public class CosmosCertificateRenewalServiceTests(Startup startup)
    : BaseTestsClass(startup)
{
    private const string Pkcs12 = "the-pkcs12-of-the-renewed-certificate";
    private const string Password = "the-password-of-the-renewed-certificate";

    // One organization per run of the class, so a reused emulator never mixes runs; every test has a project of its own.
    private static readonly string Organization = $"ren-org-{Guid.NewGuid().ToString("N")[..8]}";

    private static readonly MachineScope[] Scopes = [MachineScope.AnnotationRead, MachineScope.ConfigurationRead];

    private IContainerRepositoryProvider Repositories => Context.Services.GetRequiredService<IContainerRepositoryProvider>();

    private IOptions<JsonSerializerOptions> SerializerOptions => Context.Services.GetRequiredService<IOptions<JsonSerializerOptions>>();

    [Fact]
    public async Task Renew_WritesTheMachineAndItsRecordInOneBatch_WithoutASecret()
    {
        var project = NewProject();
        var machine = await CreateMachineAsync(project);
        var storage = new InterceptedRepositoryProvider(Repositories);
        var authority = new CountingAuthority();
        var caller = CallerOf(machine) with { CorrelationId = "invocation-renew" };

        var result = await Renewal(storage, authority).RenewAsync(Organization, project, machine.Id, machine.CertificateThumbprint!, caller);

        result.Outcome.Should().Be(CertificateRenewalOutcome.Success);
        result.Thumbprint.Should().Be(authority.Issued.Single().Thumbprint);
        result.Password.Should().Be(Password);
        var renewed = (await ReadAsync(project, machine.Id))!;
        ShouldBeRenewed(renewed, machine, authority.Issued.Single());
        result.LastRenewalAt.Should().Be(renewed.LastRenewalAt);

        var record = (await RecordsAsync(project)).Should().ContainSingle().Subject;
        record.ShouldMatch(new ExpectedAccessAudit(AccessAuditAction.MachineCertificateRenewed, $"{Organization}.{project}", caller)
        {
            PartitionKey = Partition(project),
            Target = AccessAuditTarget.Machine(machine.Id),
            OldValue = AccessAuditValues.MachineCertificate(machine.CertificateThumbprint, machine.NotAfter),
            NewValue = AccessAuditValues.MachineCertificate(renewed.CertificateThumbprint, renewed.NotAfter),
            Detail = $"The previous certificate works until {renewed.PreviousValidUntil:O}.",
        });

        var batch = storage.Interceptor.Batches.Should().ContainSingle().Subject;
        batch.Operations.Select(operation => (operation.Kind, operation.Id)).Should().Equal((BatchOperationKind.Replace, machine.Id), (BatchOperationKind.Create, record.Id));
        batch.Operations[0].IfMatchEtag.Should().Be(machine.ETag);

        // The certificate and its password are given to the machine only.
        foreach (var id in new[] { machine.Id, record.Id })
        {
            (await ReadRawAsync(project, id)).Should().NotContain(Pkcs12).And.NotContain(Convert.ToBase64String(PfxBytes)).And.NotContain(Password);
        }
    }

    [Theory]
    [InlineData(10, 10)]
    [InlineData(3, 3)]
    [InlineData(20, 7)]
    public async Task Renew_TheOverlap_NeverOutlivesTheReplacedCertificate(int remainingDays, int overlapDays)
    {
        var project = NewProject();
        var machine = await CreateMachineAsync(project, item => item with { NotAfter = DateTimeOffset.UtcNow.AddDays(remainingDays) });
        var options = new MachineAuthenticationOptions { RenewalOverlapDays = remainingDays == 10 ? 30 : 7 };

        await Renewal(Repositories, new CountingAuthority(), options).RenewAsync(Organization, project, machine.Id, machine.CertificateThumbprint!, CallerOf(machine));

        (await ReadAsync(project, machine.Id))!.PreviousValidUntil.Should().BeCloseTo(DateTimeOffset.UtcNow.AddDays(overlapDays), TimeSpan.FromMinutes(5));
    }

    // A reset of the API key lands between the read and the write: both changes stay, one certificate is issued.
    [Fact]
    public async Task Renew_OverAConcurrentReset_KeepsBoth()
    {
        var project = NewProject();
        var machine = await CreateMachineAsync(project, item => item with { CredentialKind = MachineCredentialKind.CertificateAndApiKey, HashedSecret = "hash-1" });
        var storage = new InterceptedRepositoryProvider(Repositories);
        var authority = new CountingAuthority();
        storage.Interceptor.AfterRead = Times(1, () => PatchAsync(project, machine.Id, PatchOperation.Set($"/{nameof(MachineAccessEntity.HashedSecret)}", "hash-2")));

        var result = await Renewal(storage, authority).RenewAsync(Organization, project, machine.Id, machine.CertificateThumbprint!, CallerOf(machine));

        result.Outcome.Should().Be(CertificateRenewalOutcome.Success);
        storage.Interceptor.Batches.Select(batch => batch.StatusCode).Should().Equal(HttpStatusCode.PreconditionFailed, HttpStatusCode.OK);
        var renewed = (await ReadAsync(project, machine.Id))!;
        renewed.HashedSecret.Should().Be("hash-2");
        ShouldBeRenewed(renewed, machine, authority.Issued.Should().ContainSingle().Subject);
        (await RecordsAsync(project)).Should().ContainSingle();
    }

    [Fact]
    public async Task Renew_OfAMachineThatKeepsChanging_IsAConflict_AndChangesNoCertificate()
    {
        var project = NewProject();
        var machine = await CreateMachineAsync(project);
        var storage = new InterceptedRepositoryProvider(Repositories);
        var authority = new CountingAuthority();
        var writes = 0;
        storage.Interceptor.AfterRead = _ => PatchAsync(project, machine.Id, PatchOperation.Set($"/{nameof(MachineAccessEntity.HashedSecret)}", $"hash-{++writes}"));

        var renew = () => Renewal(storage, authority).RenewAsync(Organization, project, machine.Id, machine.CertificateThumbprint!, CallerOf(machine));

        (await renew.Should().ThrowAsync<ConflictException>()).Which.ErrorCode.Should().Be(ErrorCodes.Conflict);
        storage.Interceptor.Batches.Should().HaveCount(3).And.OnlyContain(batch => batch.StatusCode == HttpStatusCode.PreconditionFailed);
        writes.Should().Be(4, "the read after the last attempt still decides");
        authority.Issued.Should().ContainSingle("the certificate of the first attempt is kept for the next ones");
        (await ReadAsync(project, machine.Id))!.CertificateThumbprint.Should().Be(machine.CertificateThumbprint);
        (await RecordsAsync(project)).Should().BeEmpty();

        // The presented certificate is still the current one, so the machine tries again.
        (await Renewal(Repositories, authority).RenewAsync(Organization, project, machine.Id, machine.CertificateThumbprint!, CallerOf(machine)))
            .Outcome.Should().Be(CertificateRenewalOutcome.Success);
    }

    [Fact]
    public async Task Renew_AfterAnotherInstanceRenewed_IsAlreadyRenewed_AndKeepsItsCertificate()
    {
        var project = NewProject();
        var machine = await CreateMachineAsync(project);
        var storage = new InterceptedRepositoryProvider(Repositories);
        var other = new CountingAuthority();
        storage.Interceptor.AfterRead = Times(1, () => Renewal(Repositories, other).RenewAsync(Organization, project, machine.Id, machine.CertificateThumbprint!, CallerOf(machine)));

        var result = await Renewal(storage, new CountingAuthority()).RenewAsync(Organization, project, machine.Id, machine.CertificateThumbprint!, CallerOf(machine));

        result.Outcome.Should().Be(CertificateRenewalOutcome.AlreadyRenewed);
        result.Pkcs12.Should().BeNull();
        result.Password.Should().BeNull();
        var stored = (await ReadAsync(project, machine.Id))!;
        ShouldBeRenewed(stored, machine, other.Issued.Single());
        result.LastRenewalAt.Should().Be(stored.LastRenewalAt);
        (await RecordsAsync(project)).Should().ContainSingle("one renewal was made");
    }

    // The write that beats the last attempt is the renewal of another instance: no conflict to retry, the machine has its
    // new certificate.
    [Fact]
    public async Task Renew_WhoseLastAttemptLosesToAnotherRenewal_IsAlreadyRenewed()
    {
        var project = NewProject();
        var machine = await CreateMachineAsync(project);
        var storage = new InterceptedRepositoryProvider(Repositories);
        var other = new CountingAuthority();
        var reads = 0;
        storage.Interceptor.AfterRead = _ => ++reads switch
        {
            1 or 2 => PatchAsync(project, machine.Id, PatchOperation.Set($"/{nameof(MachineAccessEntity.HashedSecret)}", $"hash-{reads}")),
            3 => Renewal(Repositories, other).RenewAsync(Organization, project, machine.Id, machine.CertificateThumbprint!, CallerOf(machine)),
            _ => Task.CompletedTask,
        };

        var result = await Renewal(storage, new CountingAuthority()).RenewAsync(Organization, project, machine.Id, machine.CertificateThumbprint!, CallerOf(machine));

        storage.Interceptor.Batches.Should().HaveCount(3);
        result.Outcome.Should().Be(CertificateRenewalOutcome.AlreadyRenewed);
        result.Pkcs12.Should().BeNull();
        ShouldBeRenewed((await ReadAsync(project, machine.Id))!, machine, other.Issued.Single());
        (await RecordsAsync(project)).Should().ContainSingle();
    }

    // A short certificate is in its window from the start. A second renewal would push the first certificate out of the
    // one place a previous certificate has, while its holders were told that it works.
    [Fact]
    public async Task Renew_DuringTheOverlap_Waits_AndKeepsThePreviousCertificate()
    {
        var project = NewProject();
        var machine = await CreateMachineAsync(project, item => item with { CertificateLifetimeDays = 20 });
        var service = Renewal(Repositories, new CountingAuthority());
        var first = await service.RenewAsync(Organization, project, machine.Id, machine.CertificateThumbprint!, CallerOf(machine));
        var renewed = (await ReadAsync(project, machine.Id))!;

        var second = await service.RenewAsync(Organization, project, machine.Id, first.Thumbprint!, CallerOf(machine));

        second.Outcome.Should().Be(CertificateRenewalOutcome.NotInRenewalWindow);
        second.Message.Should().Contain("renewal window").And.Contain($"{renewed.PreviousValidUntil:O}");
        (await ReadAsync(project, machine.Id))!.ETag.Should().Be(renewed.ETag);

        // The overlap has ended: the machine renews again.
        await PatchAsync(project, machine.Id, PatchOperation.Set($"/{nameof(MachineAccessEntity.PreviousValidUntil)}", DateTimeOffset.UtcNow.AddMinutes(-1)));
        (await service.RenewAsync(Organization, project, machine.Id, first.Thumbprint!, CallerOf(machine))).Outcome.Should().Be(CertificateRenewalOutcome.Success);
        (await ReadAsync(project, machine.Id))!.PreviousThumbprint.Should().Be(first.Thumbprint);
    }

    // Else a certificate that lives shorter than the overlap could never be renewed again, and one that is renewed every
    // half of its life would find the overlap still running, with the expiry as its next try.
    [Fact]
    public async Task Renew_TheOverlap_EndsAfterAThirdOfAShortCertificate()
    {
        var project = NewProject();
        var machine = await CreateMachineAsync(project, item => item with { CertificateLifetimeDays = 6 });

        await Renewal(Repositories, new CountingAuthority()).RenewAsync(Organization, project, machine.Id, machine.CertificateThumbprint!, CallerOf(machine));

        (await ReadAsync(project, machine.Id))!.PreviousValidUntil.Should().BeCloseTo(DateTimeOffset.UtcNow.AddDays(2), TimeSpan.FromMinutes(5));
    }

    [Fact]
    public async Task Renew_OfAMachineDeletedMeanwhile_IsNotFound_AndBringsNothingBack()
    {
        var project = NewProject();
        var machine = await CreateMachineAsync(project);
        var storage = new InterceptedRepositoryProvider(Repositories);
        var repository = Repositories.GetOrganizationContainer(Organization);
        storage.Interceptor.AfterRead = Times(1, () => repository.Container.DeleteItemAsync<MachineAccessEntity>(machine.Id, repository.Key(Partition(project))));

        var result = await Renewal(storage, new CountingAuthority()).RenewAsync(Organization, project, machine.Id, machine.CertificateThumbprint!, CallerOf(machine));

        result.Outcome.Should().Be(CertificateRenewalOutcome.NotFound);
        result.Pkcs12.Should().BeNull();
        (await ReadAsync(project, machine.Id)).Should().BeNull();
        (await RecordsAsync(project)).Should().BeEmpty();
    }

    [Fact]
    public async Task Renew_AFailedBatch_GivesOutNoCertificate_AndStoresNeither()
    {
        var project = NewProject();
        var machine = await CreateMachineAsync(project);
        var storage = new InterceptedRepositoryProvider(Repositories);
        storage.Interceptor.BeforeBatch = _ => Task.FromResult<HttpStatusCode?>(HttpStatusCode.ServiceUnavailable);

        var renew = () => Renewal(storage, new CountingAuthority()).RenewAsync(Organization, project, machine.Id, machine.CertificateThumbprint!, CallerOf(machine));

        (await renew.Should().ThrowAsync<CosmosException>()).Which.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        (await ReadAsync(project, machine.Id))!.ETag.Should().Be(machine.ETag);
        (await RecordsAsync(project)).Should().BeEmpty();
    }

    // Refused by the first read: nothing is issued, written or recorded.
    [Fact]
    public async Task Renew_ThatIsRefused_IssuesAndRecordsNothing()
    {
        var project = NewProject();
        var storage = new InterceptedRepositoryProvider(Repositories);
        var authority = new CountingAuthority();
        var service = Renewal(storage, authority);
        var machine = await CreateMachineAsync(project, item => item with { PreviousThumbprint = NewThumbprint(), LastRenewalAt = DateTimeOffset.UtcNow });
        var early = await CreateMachineAsync(project, item => item with { NotAfter = DateTimeOffset.UtcNow.AddDays(31) });

        (await service.RenewAsync(Organization, project, machine.Id, NewThumbprint(), CallerOf(machine))).Outcome.Should().Be(CertificateRenewalOutcome.NotFound);
        (await service.RenewAsync(Organization, project, machine.Id, machine.PreviousThumbprint!, CallerOf(machine))).Outcome.Should().Be(CertificateRenewalOutcome.AlreadyRenewed);
        (await service.RenewAsync(Organization, project, early.Id, early.CertificateThumbprint!, CallerOf(early))).Outcome.Should().Be(CertificateRenewalOutcome.NotInRenewalWindow);

        authority.Issued.Should().BeEmpty();
        storage.Interceptor.Batches.Should().BeEmpty();
        (await RecordsAsync(project)).Should().BeEmpty();
    }

    private static byte[] PfxBytes => System.Text.Encoding.UTF8.GetBytes(Pkcs12);

    private static string NewProject() => $"p-{Guid.NewGuid().ToString("N")[..12]}";

    private static string NewThumbprint() => Guid.NewGuid().ToString("N").ToUpperInvariant();

    private static string Partition(string project) => $"{project}.access";

    // The machine renews its own certificate.
    private static AccessCaller CallerOf(MachineAccessEntity machine) => new(AuditActor.Machine(machine.Id));

    // Runs the step after the first reads only.
    private static Func<string, Task> Times(int count, Func<Task> step)
    {
        return _ => count-- > 0 ? step() : Task.CompletedTask;
    }

    // The whole certificate is replaced, the replaced one is the previous, and nothing else of the machine changes.
    private static void ShouldBeRenewed(MachineAccessEntity renewed, MachineAccessEntity machine, IssuedCertificate issued)
    {
        renewed.CertificateThumbprint.Should().Be(issued.Thumbprint);
        renewed.CertificateSerialNumber.Should().Be(issued.SerialNumber);
        renewed.NotBefore.Should().Be(issued.NotBefore);
        renewed.NotAfter.Should().Be(issued.NotAfter);
        renewed.PreviousThumbprint.Should().Be(machine.CertificateThumbprint);
        renewed.PreviousValidUntil.Should().BeCloseTo(DateTimeOffset.UtcNow.AddDays(7), TimeSpan.FromMinutes(5));
        renewed.LastRenewalAt.Should().BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(5));
        renewed.CredentialKind.Should().Be(machine.CredentialKind);
        renewed.Scopes.Should().Equal(machine.Scopes);
        renewed.AnnotationKey.Should().Be(machine.AnnotationKey);
        renewed.CertificateLifetimeDays.Should().Be(machine.CertificateLifetimeDays);
    }

    private CosmosCertificateRenewalService Renewal(IContainerRepositoryProvider repositories, IClientCertificateAuthority authority, MachineAuthenticationOptions? options = null) => new(
        repositories,
        authority,
        Options.Create(options ?? new MachineAuthenticationOptions()),
        SerializerOptions,
        NullLogger<CosmosCertificateRenewalService>.Instance,
        Context.Services.GetRequiredService<AccessAuditRecords>());

    // A machine whose certificate expires in 15 days, inside the default renewal window of 30; as stored, with its ETag.
    private async Task<MachineAccessEntity> CreateMachineAsync(string project, Func<MachineAccessEntity, MachineAccessEntity>? change = null)
    {
        var id = Guid.NewGuid().ToString("D");
        var machine = new MachineAccessEntity
        {
            PartitionKey = Partition(project),
            Organization = Organization,
            Id = id,
            ObjectId = id,
            AccessKey = "***",
            Scopes = [.. Scopes],
            AnnotationKey = "sbt.north",
            CredentialKind = MachineCredentialKind.Certificate,
            CertificateThumbprint = NewThumbprint(),
            CertificateSerialNumber = "01",
            CertificateLifetimeDays = 90,
            NotBefore = DateTimeOffset.UtcNow.AddDays(-75),
            NotAfter = DateTimeOffset.UtcNow.AddDays(15),
        };
        var repository = Repositories.GetOrganizationContainer(Organization);
        await repository.Container.CreateItemAsync(change?.Invoke(machine) ?? machine, repository.Key(machine.PartitionKey));

        return (await ReadAsync(project, id))!;
    }

    private async Task PatchAsync(string project, string id, PatchOperation operation)
    {
        var repository = Repositories.GetOrganizationContainer(Organization);
        await repository.Container.PatchItemAsync<MachineAccessEntity>(id, repository.Key(Partition(project)), [operation]);
    }

    private Task<MachineAccessEntity?> ReadAsync(string project, string id)
    {
        var repository = Repositories.GetOrganizationContainer(Organization);
        return repository.Container.TryReadItemAsync(
            id,
            repository.Key(Partition(project)),
            stream => stream.DeserializeSystemTextJson<MachineAccessEntity>(SerializerOptions.Value));
    }

    private async Task<string> ReadRawAsync(string project, string id)
    {
        var repository = Repositories.GetOrganizationContainer(Organization);
        using var response = await repository.Container.ReadItemStreamAsync(id, repository.Key(Partition(project)));
        response.EnsureSuccessStatusCode();
        using var document = await JsonDocument.ParseAsync(response.Content);
        return document.RootElement.GetRawText();
    }

    private Task<IReadOnlyList<AccessAuditEntity>> RecordsAsync(string project)
    {
        return StoredAccessAudit.ReadAsync(Repositories, Organization, Partition(project));
    }

    // Issues without a key, and counts: a certificate issued twice for one renewal would be one that nobody gets.
    private sealed class CountingAuthority : IClientCertificateAuthority
    {
        public List<IssuedCertificate> Issued { get; } = [];

        public Task<IssuedCertificate> IssueCertificateAsync(string organization, string project, string machineAccessId, int lifetimeDays)
        {
            var issued = new IssuedCertificate(PfxBytes, Password, NewThumbprint(), Guid.NewGuid().ToString("N"), DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddDays(lifetimeDays));
            Issued.Add(issued);
            return Task.FromResult(issued);
        }

        public Task<IssuedCertificate> IssueSharedCertificateAsync(string organization, string project, string label, int lifetimeDays) => throw new NotSupportedException();
    }
}
