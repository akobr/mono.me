using System.Security.Cryptography.X509Certificates;
using _42.Platform.Storyteller.Accessing;
using Azure.Security.KeyVault.Keys;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace _42.Platform.Storyteller.Access.Certificates.Azure.KeyVault.UnitTests;

public class KeyVaultCertificateAuthorityProviderTests
{
    private readonly FakeVault _vault = new();
    private readonly ConfigurationCertificateAuthorityStore _database = new();
    private readonly MachineAuthenticationOptions _options = new()
    {
        TrustDomain = "test.platform",
        Authority = { Kind = CertificateAuthorityKind.KeyVault },
    };

    [Fact]
    public async Task ReadingTheAuthority_CreatesNothing()
    {
        var provider = CreateProvider();

        (await provider.FindActiveAsync()).ShouldBeNull();
        (await provider.GetTrustedAsync()).ShouldBeEmpty();

        _vault.Created.ShouldBeEmpty();
        (await GetRecordAsync()).ShouldBeNull();
    }

    [Fact]
    public async Task TheFirstCertificate_CreatesTheAuthorityWithAKeyThatStaysInTheVault()
    {
        var material = await CreateProvider().GetActiveAsync();

        var request = _vault.Requests.ShouldHaveSingleItem();
        request.Name.ShouldBe("storyteller-machine-ca");
        request.KeySize.ShouldBe(4096);
        request.Exportable.ShouldBe(false);
        request.KeyOperations.ShouldBe([KeyOperation.Sign, KeyOperation.Verify]);

        var record = (await GetRecordAsync()).ShouldNotBeNull();
        record.Version.ShouldBe("kv.1");
        record.KeyVaultKeyIdentifier.ShouldBe(_vault.Created.Single().ToString());
        record.Pkcs12Data.ShouldBeNull();
        record.CertificateData.ShouldBe(material.Certificate.RawData);

        material.Certificate.HasPrivateKey.ShouldBeFalse();
        material.Certificate.Subject.ShouldBe("CN=2S Platform Machine CA, O=test.platform");
        material.Certificate.Extensions.OfType<X509BasicConstraintsExtension>().Single().CertificateAuthority.ShouldBeTrue();
        _vault.Disabled.ShouldBeEmpty();
    }

    [Fact]
    public async Task AStoredAuthority_IsUsedByEveryInstance()
    {
        var first = await CreateProvider().GetActiveAsync();
        var second = CreateProvider();

        (await second.GetActiveAsync()).Certificate.Thumbprint.ShouldBe(first.Certificate.Thumbprint);
        (await second.FindActiveAsync()).ShouldNotBeNull().Certificate.Thumbprint.ShouldBe(first.Certificate.Thumbprint);
        _vault.Created.ShouldHaveSingleItem();
    }

    [Fact]
    public async Task CallsAtOnceInOneInstance_CreateOneKeyVersion()
    {
        var provider = CreateProvider();

        var materials = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(provider.GetActiveAsync)));

        materials.Select(material => material.Certificate.Thumbprint).Distinct().ShouldHaveSingleItem();
        _vault.Created.ShouldHaveSingleItem();
    }

    // Both find no authority and create a key version; the store keeps the first certificate.
    [Fact]
    public async Task TwoInstancesAtOnce_EndWithOneAuthority_AndTheLoserDisablesItsKeyVersion()
    {
        var bothCreatedAKey = new TaskCompletionSource();
        var waiting = 0;

        async Task StoreTogetherAsync(Func<Task> store)
        {
            if (Interlocked.Increment(ref waiting) == 2)
            {
                bothCreatedAKey.SetResult();
            }

            await bothCreatedAKey.Task.WaitAsync(TimeSpan.FromSeconds(30));
            await store();
        }

        var first = CreateProvider(new ScriptedStore(_database) { OnStore = StoreTogetherAsync });
        var second = CreateProvider(new ScriptedStore(_database) { OnStore = StoreTogetherAsync });

        var materials = await Task.WhenAll(first.GetActiveAsync(), second.GetActiveAsync());

        _vault.Created.Count.ShouldBe(2);
        materials[0].Certificate.Thumbprint.ShouldBe(materials[1].Certificate.Thumbprint);

        var trusted = (await first.GetTrustedAsync()).ShouldHaveSingleItem();
        trusted.Thumbprint.ShouldBe(materials[0].Certificate.Thumbprint);
        (await second.GetTrustedAsync()).ShouldHaveSingleItem().Thumbprint.ShouldBe(trusted.Thumbprint);

        var winner = new Uri((await GetRecordAsync()).ShouldNotBeNull().KeyVaultKeyIdentifier!);
        _vault.Disabled.ShouldHaveSingleItem().ShouldBe(_vault.Created.Single(key => key != winner));
    }

    // The Cosmos DB client repeats a create whose answer got lost: the second one conflicts with the own record.
    [Fact]
    public async Task ACreateRepeatedAfterALostAnswer_KeepsTheOwnKeyVersionEnabled()
    {
        var store = new ScriptedStore(_database)
        {
            OnStore = async create =>
            {
                await create();
                await create();
            },
        };

        var material = await CreateProvider(store).GetActiveAsync();

        _vault.Disabled.ShouldBeEmpty();
        (await GetRecordAsync()).ShouldNotBeNull().CertificateData.ShouldBe(material.Certificate.RawData);
    }

    [Fact]
    public async Task AFailedCreate_DisablesNothing_AndTheNextCertificateTriesAgain()
    {
        var store = new ScriptedStore(_database) { OnStore = _ => throw new TimeoutException("the store is away") };
        var provider = CreateProvider(store);

        await Should.ThrowAsync<TimeoutException>(provider.GetActiveAsync);
        _vault.Disabled.ShouldBeEmpty();
        (await provider.FindActiveAsync()).ShouldBeNull();

        store.OnStore = create => create();
        var material = await provider.GetActiveAsync();

        _vault.Created.Count.ShouldBe(2);
        (await GetRecordAsync()).ShouldNotBeNull().CertificateData.ShouldBe(material.Certificate.RawData);
    }

    // The write arrived although its answer didn't, so the key version must stay usable.
    [Fact]
    public async Task ACreateThatTimedOutButWasStored_IsFoundByTheNextCertificate()
    {
        var store = new ScriptedStore(_database)
        {
            OnStore = async create =>
            {
                await create();
                throw new TimeoutException("the answer is lost");
            },
        };
        var provider = CreateProvider(store);

        await Should.ThrowAsync<TimeoutException>(provider.GetActiveAsync);

        (await provider.GetTrustedAsync()).ShouldHaveSingleItem();
        await provider.GetActiveAsync();
        _vault.Created.ShouldHaveSingleItem();
        _vault.Disabled.ShouldBeEmpty();
    }

    [Fact]
    public async Task AStoreThatCannotBeRead_NeverLeadsToANewKey()
    {
        var store = new ScriptedStore(_database);
        var options = new MachineAuthenticationOptions { Authority = { RefreshInterval = TimeSpan.Zero } };
        var provider = CreateProvider(store, options);

        // The cache holds "no authority" when the store fails, which must not count as an answer.
        (await provider.FindActiveAsync()).ShouldBeNull();
        store.ReadFailure = new TimeoutException("the store is away");

        await Should.ThrowAsync<TimeoutException>(provider.GetActiveAsync);
        _vault.Created.ShouldBeEmpty();
    }

    [Fact]
    public async Task AKeyVersionThatCannotBeDisabled_DoesNotFailTheCertificate()
    {
        _vault.UpdateFailure = new InvalidOperationException("no permission");
        var other = CreateProvider();
        var store = new ScriptedStore(_database)
        {
            OnStore = async create =>
            {
                await other.GetActiveAsync();
                await create();
            },
        };

        var material = await CreateProvider(store).GetActiveAsync();

        material.Certificate.Thumbprint.ShouldBe((await other.GetActiveAsync()).Certificate.Thumbprint);
    }

    // The database can still hold the authority of the kind Cosmos, whose key anybody with the database has.
    [Fact]
    public async Task ALocalAuthorityInTheStore_IsNeitherUsedNorTrusted()
    {
        var local = new LocalCertificateAuthorityProvider(
            _database,
            Options.Create(new MachineAuthenticationOptions { TrustDomain = "test.platform" }),
            NullLogger<LocalCertificateAuthorityProvider>.Instance);
        var localAuthority = await local.GetActiveAsync();
        var provider = CreateProvider();

        (await provider.FindActiveAsync()).ShouldBeNull();
        (await provider.GetTrustedAsync()).ShouldBeEmpty();

        var material = await provider.GetActiveAsync();

        material.Certificate.Thumbprint.ShouldNotBe(localAuthority.Certificate.Thumbprint);
        (await provider.GetTrustedAsync()).ShouldHaveSingleItem().Thumbprint.ShouldBe(material.Certificate.Thumbprint);
        (await local.GetTrustedAsync()).ShouldHaveSingleItem().Thumbprint.ShouldBe(localAuthority.Certificate.Thumbprint);
    }

    // The empty trust list was cached before the first certificate.
    [Fact]
    public async Task TheInstanceThatCreatesTheAuthority_TrustsItAtOnce()
    {
        var provider = CreateProvider();
        (await provider.GetTrustedAsync()).ShouldBeEmpty();

        var material = await provider.GetActiveAsync();

        (await provider.GetTrustedAsync()).ShouldHaveSingleItem().Thumbprint.ShouldBe(material.Certificate.Thumbprint);
        (await provider.FindActiveAsync()).ShouldNotBeNull();
    }

    [Fact]
    public async Task WithoutAutoBootstrap_ACertificateFailsWithoutAKey()
    {
        _options.Authority.IsAutoBootstrapEnabled = false;

        var exception = await Should.ThrowAsync<InvalidOperationException>(CreateProvider().GetActiveAsync);

        exception.Message.ShouldContain("MachineAuth:Authority:IsAutoBootstrapEnabled");
        _vault.Created.ShouldBeEmpty();
    }

    private KeyVaultCertificateAuthorityProvider CreateProvider(
        ICertificateAuthorityStore? store = null,
        MachineAuthenticationOptions? options = null)
    {
        return new KeyVaultCertificateAuthorityProvider(
            _vault,
            store ?? _database,
            Options.Create(options ?? _options),
            Options.Create(new KeyVaultCertificateAuthorityOptions()),
            NullLogger<KeyVaultCertificateAuthorityProvider>.Instance);
    }

    private async Task<Accessing.Model.CertificateAuthorityRecord?> GetRecordAsync()
    {
        return await _database.GetActiveRecordAsync(CertificateAuthorityKind.KeyVault);
    }
}
