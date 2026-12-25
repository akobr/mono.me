#nullable enable

using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading.Tasks;
using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Entities.Access;
using FluentAssertions;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Newtonsoft.Json.Linq;
using Xunit;

namespace _42.Platform.Storyteller.Backend.CosmosDb.UnitTests;

// The certificate of a machine is what its document says at the moment of the read (424-437): a write of the document is
// seen by the next read, and a machine without a document, or without a certificate of its own, has none.
public class CosmosClientCertificateStoreTests(Startup startup)
    : BaseTestsClass(startup)
{
    private const string Org = TestConstants.Organization;

    private static readonly MachineScope[] Granted = [MachineScope.AnnotationRead, MachineScope.AnnotationWrite, MachineScope.SecretsRead];

    private OrganizationContainer Repository => Context.Services.GetRequiredService<IContainerRepositoryProvider>().GetOrganizationContainer(Org);

    // One store for the whole test: an answer kept from an earlier read would show.
    private IClientCertificateStore Store => Context.Services.GetRequiredService<IClientCertificateStore>();

    [Fact]
    public void Registration_IsTheStoreOfTheMachineDocuments()
    {
        Store.Should().BeOfType<CosmosClientCertificateStore>();
    }

    [Theory]
    [InlineData(MachineCredentialKind.Certificate)]
    [InlineData(MachineCredentialKind.CertificateAndApiKey)]
    public async Task Get_IsWhatTheMachineDocumentHolds(MachineCredentialKind kind)
    {
        var project = NewProject();
        var machine = NewMachine(project, kind) with
        {
            PreviousThumbprint = NewThumbprint(),
            PreviousValidUntil = DateTimeOffset.UtcNow.AddDays(7),
            LastRenewalAt = DateTimeOffset.UtcNow,
        };
        await StoreAsync(machine);

        var record = await Store.GetByMachineAccessIdAsync(Org, project, machine.Id);

        record.Should().BeEquivalentTo(new CertificateRecord(
            machine.Id,
            machine.CertificateThumbprint!,
            machine.PreviousThumbprint,
            machine.PreviousValidUntil,
            machine.CertificateSerialNumber,
            machine.NotBefore,
            machine.NotAfter,
            IsRevoked: false,
            Granted,
            machine.AnnotationKey,
            machine.LastRenewalAt,
            kind));
    }

    [Fact]
    public async Task Get_AfterEachWriteOfTheMachine_IsTheNewState()
    {
        var project = NewProject();
        var machine = NewMachine(project, MachineCredentialKind.Certificate);
        (await Store.GetByMachineAccessIdAsync(Org, project, machine.Id)).Should().BeNull();

        await StoreAsync(machine);
        (await Store.GetByMachineAccessIdAsync(Org, project, machine.Id))!.Thumbprint.Should().Be(machine.CertificateThumbprint);

        var renewed = machine with { CertificateThumbprint = NewThumbprint(), PreviousThumbprint = machine.CertificateThumbprint };
        await StoreAsync(renewed);
        var record = await Store.GetByMachineAccessIdAsync(Org, project, machine.Id);
        record!.Thumbprint.Should().Be(renewed.CertificateThumbprint);
        record.PreviousThumbprint.Should().Be(machine.CertificateThumbprint);

        await StoreAsync(renewed with { IsRevoked = true });
        (await Store.GetByMachineAccessIdAsync(Org, project, machine.Id))!.IsRevoked.Should().BeTrue();

        await Repository.Container.DeleteItemAsync<MachineAccessEntity>(machine.Id, Key(project));
        (await Store.GetByMachineAccessIdAsync(Org, project, machine.Id)).Should().BeNull("a deleted machine has no certificate");
    }

    // Each has a thumbprint where one could be taken for a certificate of its own.
    [Fact]
    public async Task Get_AMachineWithoutACertificateOfItsOwn_IsNull()
    {
        var project = NewProject();
        var machines = new Dictionary<string, MachineAccessEntity>
        {
            ["an API key only"] = NewMachine(project, MachineCredentialKind.ApiKey),
            ["a federated machine"] = NewMachine(project, MachineCredentialKind.Federated),
            ["a machine of the identity provider"] = NewMachine(project, MachineCredentialKind.ClientCredentials),
            ["a shared certificate"] = NewMachine(project, MachineCredentialKind.CertificateAndApiKey) with { UsesSharedCertificate = true },
            ["no thumbprint"] = NewMachine(project, MachineCredentialKind.Certificate) with { CertificateThumbprint = null },
            ["an empty thumbprint"] = NewMachine(project, MachineCredentialKind.Certificate) with { CertificateThumbprint = string.Empty },
        };

        foreach (var (reason, machine) in machines)
        {
            await StoreAsync(machine);
            (await Store.GetByMachineAccessIdAsync(Org, project, machine.Id)).Should().BeNull(reason);
        }
    }

    [Fact]
    public async Task Get_InAnotherProject_IsNull()
    {
        var project = NewProject();
        var machine = NewMachine(project, MachineCredentialKind.Certificate);
        await StoreAsync(machine);

        (await Store.GetByMachineAccessIdAsync(Org, NewProject(), machine.Id)).Should().BeNull("projects are isolated");
    }

    // As stored before the serial number and the start of the validity were kept, and before the flat scopes: a preset
    // and management scopes, which grant nothing.
    [Fact]
    public async Task Get_AnOlderMachine_HasItsCertificate_WithoutWhatWasNotKept()
    {
        var project = NewProject();
        var machine = NewMachine(project, MachineCredentialKind.Certificate);
        await StoreAsync(machine);
        var stored = (await Repository.Container.ReadItemAsync<JObject>(machine.Id, Key(project))).Resource;
        stored.Remove(nameof(MachineAccessEntity.CertificateSerialNumber));
        stored.Remove(nameof(MachineAccessEntity.NotBefore));
        stored.Remove(nameof(MachineAccessEntity.Scopes));
        stored["Scope"] = "DefaultReadWrite";
        stored["ManagementScopes"] = new JArray("SchemaWrite");
        await Repository.Container.UpsertItemAsync(stored, Key(project));

        var record = await Store.GetByMachineAccessIdAsync(Org, project, machine.Id);

        record!.Thumbprint.Should().Be(machine.CertificateThumbprint);
        record.SerialNumber.Should().BeNull();
        record.NotBefore.Should().BeNull();
        record.Scopes.Should().BeEmpty();
    }

    // The records of before 424-437 (mcert.{thumbprint}) decide nothing any more: neither for a machine that is gone, nor
    // against the thumbprint of the machine document.
    [Fact]
    public async Task Get_ACertificateRecordOfBefore_IsIgnored()
    {
        var project = NewProject();
        var machine = NewMachine(project, MachineCredentialKind.Certificate);
        await RetiredCertificateRecords.StoreAsync(Repository, project, machine.Id, NewThumbprint());

        (await Store.GetByMachineAccessIdAsync(Org, project, machine.Id)).Should().BeNull("the machine has no document");

        await StoreAsync(machine);
        (await Store.GetByMachineAccessIdAsync(Org, project, machine.Id))!.Thumbprint.Should().Be(machine.CertificateThumbprint);
    }

    private static string NewProject() => $"certs-{Guid.NewGuid():N}"[..20];

    private static string NewThumbprint() => Guid.NewGuid().ToString("N").ToUpperInvariant();

    private static MachineAccessEntity NewMachine(string project, MachineCredentialKind kind)
    {
        var id = Guid.NewGuid().ToString("D");

        return new MachineAccessEntity
        {
            PartitionKey = $"{project}.access",
            Organization = Org,
            Id = id,
            ObjectId = id,
            AccessKey = "***",
            Scopes = [.. Granted],
            AnnotationKey = "exe.a.b.c",
            CredentialKind = kind,
            CertificateThumbprint = NewThumbprint(),
            CertificateSerialNumber = Guid.NewGuid().ToString("N"),
            NotBefore = DateTimeOffset.UtcNow.AddMinutes(-1),
            NotAfter = DateTimeOffset.UtcNow.AddDays(90),
        };
    }

    private PartitionKey Key(string project) => Repository.Key($"{project}.access");

    private Task StoreAsync(MachineAccessEntity machine)
    {
        return Repository.Container.UpsertItemAsync(machine, Repository.Key(machine.PartitionKey));
    }
}
