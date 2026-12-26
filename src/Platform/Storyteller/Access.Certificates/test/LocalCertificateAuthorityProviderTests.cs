using _42.Platform.Storyteller.Accessing;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace _42.Platform.Storyteller.Access.Certificates.UnitTests;

public class LocalCertificateAuthorityProviderTests
{
    private readonly MachineAuthenticationOptions _options = TestCertificateHelper.DefaultOptions;

    [Fact]
    public async Task GetActiveAsync_EmptyStore_BootstrapsCA()
    {
        var store = new ConfigurationCertificateAuthorityStore();
        var provider = new LocalCertificateAuthorityProvider(
            store,
            Options.Create(_options),
            NullLogger<LocalCertificateAuthorityProvider>.Instance);

        var material = await provider.GetActiveAsync();

        material.ShouldNotBeNull();
        material.Certificate.ShouldNotBeNull();
        material.Certificate.Subject.ShouldContain("2S Platform Machine CA");
        material.SignatureGenerator.ShouldNotBeNull();
    }

    [Fact]
    public async Task GetActiveAsync_ExistingStore_LoadsWithoutBootstrap()
    {
        var store = new ConfigurationCertificateAuthorityStore();

        // Bootstrap first.
        var provider1 = new LocalCertificateAuthorityProvider(
            store,
            Options.Create(_options),
            NullLogger<LocalCertificateAuthorityProvider>.Instance);
        var material1 = await provider1.GetActiveAsync();

        // Second provider — should load, not bootstrap.
        var provider2 = new LocalCertificateAuthorityProvider(
            store,
            Options.Create(_options),
            NullLogger<LocalCertificateAuthorityProvider>.Instance);
        var material2 = await provider2.GetActiveAsync();

        material2.Certificate.Thumbprint.ShouldBe(material1.Certificate.Thumbprint);
    }

    [Fact]
    public async Task GetActiveAsync_AutoBootstrapDisabled_Throws()
    {
        var store = new ConfigurationCertificateAuthorityStore();
        var opts = TestCertificateHelper.DefaultOptions;
        opts.Authority.IsAutoBootstrapEnabled = false;

        var provider = new LocalCertificateAuthorityProvider(
            store,
            Options.Create(opts),
            NullLogger<LocalCertificateAuthorityProvider>.Instance);

        await Should.ThrowAsync<InvalidOperationException>(() => provider.GetActiveAsync());
    }

    [Fact]
    public async Task GetTrustedAsync_ReturnsAllCertificates()
    {
        var store = new ConfigurationCertificateAuthorityStore();
        var provider = new LocalCertificateAuthorityProvider(
            store,
            Options.Create(_options),
            NullLogger<LocalCertificateAuthorityProvider>.Instance);

        // Trigger bootstrap.
        await provider.GetActiveAsync();

        var trusted = await provider.GetTrustedAsync();
        trusted.Count.ShouldBeGreaterThan(0);
    }

    [Fact]
    public async Task ReadingTheAuthority_CreatesNothing()
    {
        var store = new ConfigurationCertificateAuthorityStore();
        var provider = new LocalCertificateAuthorityProvider(
            store,
            Options.Create(_options),
            NullLogger<LocalCertificateAuthorityProvider>.Instance);

        (await provider.FindActiveAsync()).ShouldBeNull();
        (await provider.GetTrustedAsync()).ShouldBeEmpty();
        (await store.GetActiveRecordAsync(CertificateAuthorityKind.Cosmos)).ShouldBeNull();
    }

    // The answers of before the creation were cached: "no authority" and an empty trust list.
    [Fact]
    public async Task TheCreatedAuthority_IsFoundAndTrustedAtOnce()
    {
        var provider = new LocalCertificateAuthorityProvider(
            new ConfigurationCertificateAuthorityStore(),
            Options.Create(_options),
            NullLogger<LocalCertificateAuthorityProvider>.Instance);
        await provider.FindActiveAsync();
        await provider.GetTrustedAsync();

        var material = await provider.GetActiveAsync();

        (await provider.FindActiveAsync()).ShouldNotBeNull().Certificate.Thumbprint.ShouldBe(material.Certificate.Thumbprint);
        (await provider.GetTrustedAsync()).ShouldHaveSingleItem().Thumbprint.ShouldBe(material.Certificate.Thumbprint);
    }

    // An instance that found nothing asks again soon, or it would refuse the first certificates for the refresh interval.
    // One that found an authority keeps it for the whole interval.
    [Fact]
    public async Task AnAuthorityOfAnotherInstance_IsTrustedAfter30Seconds()
    {
        var store = new ConfigurationCertificateAuthorityStore();
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var options = Options.Create(_options);
        var one = new LocalCertificateAuthorityProvider(store, options, NullLogger<LocalCertificateAuthorityProvider>.Instance, clock);
        var another = new LocalCertificateAuthorityProvider(store, options, NullLogger<LocalCertificateAuthorityProvider>.Instance, clock);
        await another.FindActiveAsync();
        await another.GetTrustedAsync();

        var authority = (await one.GetActiveAsync()).Certificate.Thumbprint;

        clock.Advance(TimeSpan.FromSeconds(29));
        (await another.FindActiveAsync()).ShouldBeNull();
        (await another.GetTrustedAsync()).ShouldBeEmpty();

        clock.Advance(TimeSpan.FromSeconds(1));
        var found = (await another.FindActiveAsync()).ShouldNotBeNull();
        var trusted = await another.GetTrustedAsync();
        found.Certificate.Thumbprint.ShouldBe(authority);
        trusted.ShouldHaveSingleItem().Thumbprint.ShouldBe(authority);

        clock.Advance(_options.Authority.RefreshInterval - TimeSpan.FromSeconds(1));
        (await another.FindActiveAsync()).ShouldBeSameAs(found);
        (await another.GetTrustedAsync()).ShouldBeSameAs(trusted);
    }

    // Going back from Key Vault to a local kind: the vault's authority isn't trusted either.
    [Fact]
    public async Task AnAuthorityOfAVault_IsNeitherUsedNorTrusted()
    {
        var store = new ConfigurationCertificateAuthorityStore();
        var (vaultAuthority, _, key) = TestCertificateHelper.CreateCa();
        using var _ = key;
        await store.StoreCertificateAsync(vaultAuthority.RawData, "kv.1", "https://vault.test/keys/ca/1");
        var provider = new LocalCertificateAuthorityProvider(
            store,
            Options.Create(_options),
            NullLogger<LocalCertificateAuthorityProvider>.Instance);

        (await provider.FindActiveAsync()).ShouldBeNull();
        var material = await provider.GetActiveAsync();

        material.Certificate.Thumbprint.ShouldNotBe(vaultAuthority.Thumbprint);
        (await provider.GetTrustedAsync()).ShouldHaveSingleItem().Thumbprint.ShouldBe(material.Certificate.Thumbprint);
    }
}
