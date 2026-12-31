using System.Buffers.Text;
using System.Security.Cryptography;
using _42.Platform.Storyteller.KeyValues.Protection;
using Azure.Security.KeyVault.Keys;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xunit;

namespace _42.Platform.Storyteller.KeyValues.Azure.KeyVault.UnitTests;

// The keys of the Standard and the HSM level of one project (424-597). Production has both in one vault, where they once
// had the same name: the HSM level took the software key of the Standard level when that one came first. Lowkey Vault has
// no key types, so these tests run on FakeKeyVault.
public class KeyVaultLevelKeysTests
{
    private static readonly KeyValuePolicy Policy = new();

    private readonly FakeKeyVault _vault = new();
    private readonly KeyValueScope _scope = new("acme", "billing", "0a1b2c3d4e5f");
    private readonly RecordingLogger _logger = new();

    private string StandardName => KeyVaultKeyProvider.GetKeyName("kek-", _scope);

    private string HsmName => KeyVaultKeyProvider.GetKeyName("hsm-", _scope);

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task StandardFirst_ThenHsm_AreTwoKeys_OfTheirOwnTypes()
    {
        var standard = await Standard().WrapAsync(_scope, Policy, NewDataKey(), Cancellation);
        var hsm = await Hsm().WrapAsync(_scope, Policy, NewDataKey(), Cancellation);

        _vault.KeyTypes.Should().BeEquivalentTo(new Dictionary<string, string>
        {
            [StandardName] = FakeKeyVault.Software,
            [HsmName] = FakeKeyVault.Hardware,
        });
        standard.KeyId.Should().Contain($"/keys/{StandardName}/");
        hsm.KeyId.Should().Contain($"/keys/{HsmName}/");
    }

    [Fact]
    public async Task HsmFirst_ThenStandard_AreTwoKeys_OfTheirOwnTypes()
    {
        await Hsm().EnsureKeyAsync(_scope, Policy, Cancellation);
        await Standard().EnsureKeyAsync(_scope, Policy, Cancellation);

        _vault.KeyTypes.Should().BeEquivalentTo(new Dictionary<string, string>
        {
            [StandardName] = FakeKeyVault.Software,
            [HsmName] = FakeKeyVault.Hardware,
        });
    }

    [Theory]
    [InlineData(KeyValueProtection.Standard)]
    [InlineData(KeyValueProtection.Hsm)]
    public async Task ARotationOfOneLevel_LeavesTheOtherAlone(KeyValueProtection rotated)
    {
        var standard = Standard();
        var hsm = Hsm();
        var standardBefore = await standard.EnsureKeyAsync(_scope, Policy, Cancellation);
        var hsmBefore = await hsm.EnsureKeyAsync(_scope, Policy, Cancellation);

        var info = await (rotated == KeyValueProtection.Hsm ? hsm : standard).RotateAsync(_scope, Policy, Cancellation);

        var (own, other) = rotated == KeyValueProtection.Hsm ? (hsmBefore, standardBefore) : (standardBefore, hsmBefore);
        info.KeyId.Should().Be(own.KeyId);
        info.CurrentKeyVersion.Should().NotBe(own.CurrentKeyVersion);
        _vault.CurrentVersion(rotated == KeyValueProtection.Hsm ? StandardName : HsmName).Should().Be(other.CurrentKeyVersion);
    }

    [Fact]
    public async Task ASoftwareKeyUnderTheHsmName_IsRefused_ByEverythingButAnUnwrap()
    {
        _vault.Add(HsmName, FakeKeyVault.Software);
        var hsm = Hsm();
        var dataKey = NewDataKey();

        // an envelope of the time before the check, which the emulator skips
        var former = await Hsm(emulator: true).WrapAsync(_scope, Policy, dataKey, Cancellation);
        var version = _vault.CurrentVersion(HsmName);

        await ShouldBeRefusedAsync(() => hsm.EnsureKeyAsync(_scope, Policy, Cancellation));
        await ShouldBeRefusedAsync(() => hsm.WrapAsync(_scope, Policy, dataKey, Cancellation));
        await ShouldBeRefusedAsync(() => hsm.GetKeyInfoAsync(_scope, Policy, Cancellation));
        await ShouldBeRefusedAsync(() => hsm.RotateAsync(_scope, Policy, Cancellation));

        _vault.CurrentVersion(HsmName).Should().Be(version, "a key that was never accepted is not rotated");
        (await hsm.UnwrapAsync(_scope, Policy, ToEncryptedValue(former), Cancellation)).Should().Equal(dataKey);
        _logger.Errors.Should().NotBeEmpty().And.OnlyContain(message => message.Contains(HsmName) && message.Contains(version) && message.Contains("type RSA, not RSA-HSM"));
    }

    // The secrets of the time when both levels had one key: the envelope names the key, not the prefix of today.
    [Fact]
    public async Task AnEnvelopeLockedUnderTheFormerName_StillOpens_AndTheNextWrapUsesTheNewKey()
    {
        var dataKey = NewDataKey();
        var former = await Standard().WrapAsync(_scope, Policy, dataKey, Cancellation);
        _vault.Add(StandardName, FakeKeyVault.Software);
        var hsm = Hsm();

        (await hsm.UnwrapAsync(_scope, Policy, ToEncryptedValue(former), Cancellation)).Should().Equal(dataKey);
        _vault.KeyTypes.Should().NotContainKey(HsmName, "an unwrap creates no key");

        var moved = await hsm.WrapAsync(_scope, Policy, dataKey, Cancellation);
        moved.KeyId.Should().Contain($"/keys/{HsmName}/");
        (await hsm.UnwrapAsync(_scope, Policy, ToEncryptedValue(moved), Cancellation)).Should().Equal(dataKey);
        (await hsm.UnwrapAsync(_scope, Policy, ToEncryptedValue(former), Cancellation)).Should().Equal(dataKey);
    }

    // A rotation keeps the type of the newest version, so the check after it is the only one that sees the software key.
    [Fact]
    public async Task ARotation_OfAnAcceptedKeyThatGotASoftwareVersion_IsRefused()
    {
        var hsm = Hsm();
        await hsm.EnsureKeyAsync(_scope, Policy, Cancellation);
        _vault.Add(HsmName, FakeKeyVault.Software);

        await ShouldBeRefusedAsync(() => hsm.RotateAsync(_scope, Policy, Cancellation));
    }

    // The provider keeps the answer of its first check, and a wrap uses the newest version of the key.
    [Fact]
    public async Task ASoftwareVersionAddedLater_IsRefusedByTheNextWrap_AndAHardwareVersionHealsIt()
    {
        var hsm = Hsm();
        var dataKey = NewDataKey();
        var before = await hsm.WrapAsync(_scope, Policy, dataKey, Cancellation);
        _vault.Add(HsmName, FakeKeyVault.Software);

        await ShouldBeRefusedAsync(() => hsm.WrapAsync(_scope, Policy, dataKey, Cancellation));
        await ShouldBeRefusedAsync(() => hsm.WrapAsync(_scope, Policy, dataKey, Cancellation));
        (await hsm.UnwrapAsync(_scope, Policy, ToEncryptedValue(before), Cancellation)).Should().Equal(dataKey);

        var healed = _vault.Add(HsmName, FakeKeyVault.Hardware);

        (await hsm.WrapAsync(_scope, Policy, dataKey, Cancellation)).KeyId.Should().EndWith($"/{healed}");
    }

    [Fact]
    public async Task ARotatedHsmKey_IsCheckedOnce_NotAtEveryWrap()
    {
        var hsm = Hsm();
        await hsm.WrapAsync(_scope, Policy, NewDataKey(), Cancellation);

        // the vault rotated by itself
        var rotated = _vault.Add(HsmName, FakeKeyVault.Hardware);

        for (var index = 0; index < 3; index++)
        {
            (await hsm.WrapAsync(_scope, Policy, NewDataKey(), Cancellation)).KeyId.Should().EndWith($"/{rotated}");
        }

        _vault.Requests.Count(request => request == $"GET /keys/{HsmName}/{rotated}").Should().Be(1);
    }

    [Fact]
    public async Task TheStandardLevel_AndTheEmulator_DoNotCheckTheType()
    {
        // Lowkey Vault has only software keys
        var emulated = Hsm(emulator: true);
        await emulated.WrapAsync(_scope, Policy, NewDataKey(), Cancellation);
        _vault.KeyTypes[HsmName].Should().Be(FakeKeyVault.Software);
        _vault.Add(HsmName, FakeKeyVault.Software);
        await emulated.WrapAsync(_scope, Policy, NewDataKey(), Cancellation);

        // a project where HSM came first keeps the hardware key it has for the Standard level
        _vault.Add(StandardName, FakeKeyVault.Hardware);
        await Standard().WrapAsync(_scope, Policy, NewDataKey(), Cancellation);
        _vault.KeyTypes.Should().HaveCount(2);
    }

    [Fact]
    public async Task TheLogOfANewKey_NamesItsTypeAndPlatform()
    {
        await Hsm().EnsureKeyAsync(_scope, Policy, Cancellation);

        _logger.Messages.Should().ContainSingle(message => message.Contains($"Created the Hsm key-encryption key {HsmName}"))
            .Which.Should().Contain("type RSA-HSM, HSM platform 2");
    }

    [Fact]
    public async Task GetKeyId_IsTheIdThatIsRecorded_AndAsksNoVault()
    {
        var standard = Standard();
        var hsm = Hsm();
        var ids = (Standard: standard.GetKeyId(_scope), Hsm: hsm.GetKeyId(_scope));
        _vault.Requests.Should().BeEmpty();

        ids.Standard.Should().Be((await standard.EnsureKeyAsync(_scope, Policy, Cancellation)).KeyId);
        ids.Hsm.Should().Be((await hsm.EnsureKeyAsync(_scope, Policy, Cancellation)).KeyId);
        ids.Hsm.Should().NotBe(ids.Standard);
    }

    [Fact]
    public void GetKeyId_WithoutAVaultForTheOrganization_IsNull()
    {
        var dedicated = KeyVaultKeyProvider.CreateHsm(null, Dedicated("other"), Options());

        dedicated.GetKeyId(_scope).Should().BeNull();
        dedicated.GetKeyId(_scope with { Organization = "Other" }).Should().NotBeNull();
        dedicated.IsFormerKey(_scope, Recorded(_vault, StandardName)).Should().BeFalse();
    }

    [Fact]
    public void AFormerKey_IsAnotherNameInTheSameVault()
    {
        var hsm = Hsm();
        var elsewhere = new FakeKeyVault("elsewhere.vault.azure.net");

        hsm.IsFormerKey(_scope, Recorded(_vault, StandardName)).Should().BeTrue();
        hsm.IsFormerKey(_scope, Recorded(_vault, HsmName)).Should().BeFalse();
        hsm.IsFormerKey(_scope, Recorded(_vault, HsmName) with { KeyId = hsm.GetKeyId(_scope)!.ToUpperInvariant() }).Should().BeFalse("Key Vault compares names without case");
        hsm.IsFormerKey(_scope, Recorded(elsewhere, StandardName)).Should().BeFalse("the envelopes of another vault can't be opened with this one");
        hsm.IsFormerKey(_scope, Recorded(_vault, StandardName) with { KeyId = "kek-standard" }).Should().BeFalse("not a key id");
        hsm.IsFormerKey(_scope, null).Should().BeFalse();
    }

    // With unchanged settings nothing moves, at either level, also in a project created before instances.
    [Theory]
    [InlineData("0a1b2c3d4e5f")]
    [InlineData(null)]
    public async Task TheKeyThatTheProviderRecorded_IsNoFormerKey(string? instance)
    {
        var scope = _scope with { Instance = instance };

        foreach (var provider in new[] { Standard(), Hsm() })
        {
            provider.IsFormerKey(scope, await provider.EnsureKeyAsync(scope, Policy, Cancellation)).Should().BeFalse();
            provider.IsFormerKey(scope, await provider.GetKeyInfoAsync(scope, Policy, Cancellation)).Should().BeFalse();
            provider.IsFormerKey(scope, await provider.RotateAsync(scope, Policy, Cancellation)).Should().BeFalse("a rotation keeps the name");
        }
    }

    // A project of the time when both levels had one name: the former key, and the one of its first HSM write since.
    [Fact]
    public async Task Purge_InTheSharedVault_DeletesTheKeysOfBothLevels()
    {
        var standard = Standard();
        var hsm = Hsm();
        var policy = new KeyValuePolicy
        {
            Standard = await standard.EnsureKeyAsync(_scope, Policy, Cancellation),
            Hsm = new HsmSettings { Key = await hsm.EnsureKeyAsync(_scope, Policy, Cancellation) },
        };

        var deleted = await standard.DeleteProjectKeysAsync(_scope, policy, Cancellation) + await hsm.DeleteProjectKeysAsync(_scope, policy, Cancellation);

        deleted.Should().Be(2, "a key that the other level deleted already isn't counted again");
        _vault.KeyTypes.Should().BeEmpty();
        _vault.DeletedKeys.Should().BeEquivalentTo([StandardName, HsmName]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Purge_InAVaultOfItsOwn_DeletesTheFormerNamesToo(bool isManagedHsm)
    {
        // the policy records the new key already; the former ones are known by their names only
        var beforeInstances = KeyVaultKeyProvider.GetKeyName("kek-", _scope with { Instance = null });
        _vault.Add(StandardName, FakeKeyVault.Hardware);
        _vault.Add(beforeInstances, FakeKeyVault.Hardware);
        var neighbour = KeyVaultKeyProvider.GetKeyName("kek-", _scope with { Project = "shop" });
        _vault.Add(neighbour, FakeKeyVault.Hardware);
        var hsm = isManagedHsm ? KeyVaultKeyProvider.CreateHsm(null, Dedicated(_scope.Organization), Options()) : Hsm();
        var policy = new KeyValuePolicy { Hsm = new HsmSettings { Key = await hsm.EnsureKeyAsync(_scope, Policy, Cancellation) } };

        var deleted = await hsm.DeleteProjectKeysAsync(_scope, policy, Cancellation);

        deleted.Should().Be(3);
        _vault.DeletedKeys.Should().BeEquivalentTo([HsmName, StandardName, beforeInstances]);
        _vault.KeyTypes.Keys.Should().Equal(neighbour);
    }

    [Fact]
    public async Task Purge_NeverDeletesTheCustomersKey_AlsoUnderAFormerName()
    {
        _vault.Add(StandardName, FakeKeyVault.Hardware);
        var hsm = Hsm();
        await hsm.EnsureKeyAsync(_scope, Policy, Cancellation);
        var policy = new KeyValuePolicy { Byok = new ByokSettings { KeyUri = Recorded(_vault, StandardName).KeyId, TenantId = Guid.NewGuid().ToString() } };

        (await hsm.DeleteProjectKeysAsync(_scope, policy, Cancellation)).Should().Be(1);

        _vault.KeyTypes.Keys.Should().Equal(StandardName);
    }

    private static byte[] NewDataKey() => RandomNumberGenerator.GetBytes(32);

    private static IOptions<KeyValueOptions> Options(bool emulator = false) => Microsoft.Extensions.Options.Options.Create(new KeyValueOptions
    {
        Protection = new KeyValueProtectionOptions { Emulator = emulator },
    });

    private static ProtectionKeyInfo Recorded(FakeKeyVault vault, string name)
    {
        return new ProtectionKeyInfo { KeyId = new Uri(vault.Uri, $"keys/{name}").ToString(), CurrentKeyVersion = "1" };
    }

    private static EncryptedValue ToEncryptedValue(WrappedDataKey wrapped) => new()
    {
        KeyId = wrapped.KeyId,
        Algorithm = wrapped.Algorithm,
        WrappedKey = Base64Url.EncodeToString(wrapped.Value),
        Nonce = string.Empty,
        Ciphertext = string.Empty,
    };

    private static async Task ShouldBeRefusedAsync(Func<Task> action)
    {
        var refusal = (await action.Should().ThrowAsync<FeatureNotConfiguredException>()).Which;
        refusal.ErrorCode.Should().Be(ErrorCodes.ProtectionNotConfigured);
        refusal.Message.Should().Contain("not protected by hardware");
    }

    private KeyVaultKeyProvider Standard() => KeyVaultKeyProvider.CreateStandard(_vault.CreateClient(), Options(), _logger);

    private KeyVaultKeyProvider Hsm(bool emulator = false) => KeyVaultKeyProvider.CreateHsm(_vault.CreateClient(), new Dictionary<string, KeyClient>(), Options(emulator), _logger);

    private Dictionary<string, KeyClient> Dedicated(string organization) => new(StringComparer.OrdinalIgnoreCase) { [organization] = _vault.CreateClient() };

    private sealed class RecordingLogger : ILogger<KeyVaultKeyProvider>
    {
        private readonly List<(LogLevel Level, string Message)> _entries = [];

        public IEnumerable<string> Messages => _entries.Select(entry => entry.Message);

        public IEnumerable<string> Errors => _entries.Where(entry => entry.Level == LogLevel.Error).Select(entry => entry.Message);

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            _entries.Add((logLevel, formatter(state, exception)));
        }
    }
}
