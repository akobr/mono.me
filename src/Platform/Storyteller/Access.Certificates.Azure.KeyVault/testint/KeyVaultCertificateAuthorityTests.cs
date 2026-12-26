using System.Security.Cryptography.X509Certificates;
using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Accessing.Model;
using Microsoft.Extensions.DependencyInjection;

namespace _42.Platform.Storyteller.Access.Certificates.Azure.KeyVault.IntegrationTests;

// The authority of the kind KeyVault with a real store and a vault: instances of the API that share both.
public class KeyVaultCertificateAuthorityTests(PlatformFixture fixture) : IClassFixture<PlatformFixture>, IAsyncLifetime
{
    // Its own key per test, so the versions a test counts are its own.
    private readonly string _keyName = $"ca-{Guid.NewGuid():N}";

    public async ValueTask InitializeAsync()
    {
        await using var services = fixture.CreateInstance(CertificateAuthorityKind.Cosmos, _keyName);
        await PlatformFixture.DeleteAuthoritiesAsync(services);
    }

    public ValueTask DisposeAsync()
    {
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task ReadingTheAuthority_CreatesNothing()
    {
        await using var instance = fixture.CreateInstance(CertificateAuthorityKind.KeyVault, _keyName);
        var provider = instance.GetRequiredService<ICertificateAuthorityProvider>();

        (await provider.FindActiveAsync()).ShouldBeNull();
        (await provider.GetTrustedAsync()).ShouldBeEmpty();

        (await PlatformFixture.GetStoredAuthoritiesAsync(instance)).ShouldBeEmpty();
    }

    [Fact]
    public async Task TwoInstancesAtOnce_EndWithOneAuthorityAndOneEnabledKeyVersion()
    {
        // Neither stores its certificate before both have a key version, so both really race.
        var bothHaveAKey = new TaskCompletionSource();
        var waiting = 0;

        async Task StoreTogetherAsync(Func<Task> store)
        {
            if (Interlocked.Increment(ref waiting) == 2)
            {
                bothHaveAKey.SetResult();
            }

            await bothHaveAKey.Task.WaitAsync(TimeSpan.FromMinutes(1));
            await store();
        }

        await using var first = fixture.CreateInstance(CertificateAuthorityKind.KeyVault, _keyName, StoreTogetherAsync);
        await using var second = fixture.CreateInstance(CertificateAuthorityKind.KeyVault, _keyName, StoreTogetherAsync);
        var providers = new[] { first, second }.Select(instance => instance.GetRequiredService<ICertificateAuthorityProvider>()).ToList();

        var materials = await Task.WhenAll(providers.Select(provider => provider.GetActiveAsync()));

        var stored = (await PlatformFixture.GetStoredAuthoritiesAsync(first)).ShouldHaveSingleItem();
        stored.Id.ShouldBe("cau.kv.1");
        stored.Pkcs12Data.ShouldBeNull();

        foreach (var material in materials)
        {
            material.Certificate.RawData.ShouldBe(stored.CertificateData);
        }

        foreach (var provider in providers)
        {
            (await provider.GetTrustedAsync()).ShouldHaveSingleItem().RawData.ShouldBe(stored.CertificateData);
        }

        var versions = await fixture.GetKeyVersionsAsync(_keyName);
        versions.Count.ShouldBe(2);
        versions.Single(version => version.Value).Key.ShouldBe(stored.KeyVaultKeyIdentifier!.Split('/')[^1]);
    }

    // The first certificate of a machine creates the authority, and another instance accepts it.
    [Fact]
    public async Task ACertificateOfOneInstance_SignsInAtAnother()
    {
        await using var first = fixture.CreateInstance(CertificateAuthorityKind.KeyVault, _keyName);
        await using var second = fixture.CreateInstance(CertificateAuthorityKind.KeyVault, _keyName);

        using var certificate = await IssueMachineCertificateAsync(first, "shared-vault");

        var result = await second.GetRequiredService<IClientCertificateValidator>().ValidateAsync(certificate);
        result.ShouldNotBeNull().Organization.ShouldBe("vaultorg");
    }

    // The database holds an authority of the kind Cosmos: its key may have leaked with a backup.
    [Fact]
    public async Task ALocalAuthorityInTheDatabase_StaysThereWithoutAnyTrust()
    {
        await using var local = fixture.CreateInstance(CertificateAuthorityKind.Cosmos, _keyName);
        using var localCertificate = await IssueMachineCertificateAsync(local, "local-key");
        (await local.GetRequiredService<IClientCertificateValidator>().ValidateAsync(localCertificate)).ShouldNotBeNull();

        await using var instance = fixture.CreateInstance(CertificateAuthorityKind.KeyVault, _keyName);
        var provider = instance.GetRequiredService<ICertificateAuthorityProvider>();
        var validator = instance.GetRequiredService<IClientCertificateValidator>();

        (await provider.FindActiveAsync()).ShouldBeNull();
        (await validator.ValidateAsync(localCertificate)).ShouldBeNull();

        using var certificate = await IssueMachineCertificateAsync(instance, "vault-key");

        (await PlatformFixture.GetStoredAuthoritiesAsync(instance)).Select(entity => entity.Id).ShouldBe(["cau.1", "cau.kv.1"], ignoreOrder: true);
        (await provider.GetTrustedAsync()).ShouldHaveSingleItem();
        (await validator.ValidateAsync(certificate)).ShouldNotBeNull();
        (await validator.ValidateAsync(localCertificate)).ShouldBeNull();
    }

    private static async Task<X509Certificate2> IssueMachineCertificateAsync(IServiceProvider instance, string project)
    {
        var access = instance.GetRequiredService<IAccessService>();
        await access.CreateAccessPointAsync(
            new AccessPointCreate { Organization = "vaultorg", Project = project, OwnerId = "test-owner" },
            AccessCaller.System);
        await instance.GetRequiredService<IMachineAuthenticationPolicyStore>().SetAsync(
            "vaultorg",
            project,
            new MachineAuthenticationPolicy { CredentialKind = MachineCredentialKind.Certificate },
            AccessCaller.System);

        var machine = await access.CreateMachineAccessAsync(
            new MachineAccessCreate
            {
                Organization = "vaultorg",
                Project = project,
                Scopes = [MachineScope.AnnotationRead, MachineScope.ConfigurationRead],
            },
            AccessCaller.System);

        return X509CertificateLoader.LoadPkcs12(
            Convert.FromBase64String(machine.ShouldNotBeNull().Certificate.ShouldNotBeNull()),
            machine.CertificatePassword);
    }
}
