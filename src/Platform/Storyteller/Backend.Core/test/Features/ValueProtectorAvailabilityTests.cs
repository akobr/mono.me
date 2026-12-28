using System.Security.Cryptography;
using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Features;
using _42.Platform.Storyteller.KeyValues;
using _42.Platform.Storyteller.KeyValues.Policy;
using _42.Platform.Storyteller.KeyValues.Protection;
using Microsoft.Extensions.Options;

namespace _42.Platform.Storyteller.Backend.Core.UnitTests.Features;

// Every value is protected and read back by one class, so a level that is turned off is refused there: before the cache of
// decrypted values, and for a client-encrypted value, which needs no key of the platform (424-458).
public sealed class ValueProtectorAvailabilityTests : IDisposable
{
    private static readonly KeyValueIdentity Identity = new("acme", "billing", "default", "db.password", 1);

    private readonly SwitchableAvailability _availability = new();
    private readonly CountingProvider _provider = new(KeyValueProtection.Byok);
    private readonly EnvelopeValueProtector _protector;

    public ValueProtectorAvailabilityTests()
    {
        _protector = new EnvelopeValueProtector([_provider, new CountingProvider(KeyValueProtection.Standard)], new NoPolicies(), Options.Create(new KeyValueOptions()), _availability);
    }

    public void Dispose() => _protector.Dispose();

    [Fact]
    public async Task Unprotect_ALevelTurnedOff_IsRefused_AlsoWhenThePlaintextIsCached()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var stored = await _protector.ProtectAsync(Identity, KeyValueProtection.Byok, "s3cret", null, cancellationToken);
        (await _protector.UnprotectAsync(Identity, stored, cancellationToken)).ShouldBe("s3cret");
        (await _protector.UnprotectAsync(Identity, stored, cancellationToken)).ShouldBe("s3cret");
        _provider.Unwraps.ShouldBe(1, "the second read is answered by the cache");

        _availability.TurnOff(KeyValueProtection.Byok);
        var refusal = await Should.ThrowAsync<ConflictException>(() => _protector.UnprotectAsync(Identity, stored, cancellationToken));

        refusal.ErrorCode.ShouldBe(ErrorCodes.FeatureNotOffered);
        _provider.Unwraps.ShouldBe(1);

        _availability.TurnOff();
        (await _protector.UnprotectAsync(Identity, stored, cancellationToken)).ShouldBe("s3cret", "nothing was lost");
    }

    [Fact]
    public async Task Unprotect_AClientEncryptedValue_IsRefusedToo()
    {
        var stored = new StoredValue { Protection = KeyValueProtection.Hyok, Value = "the document of the customer" };
        (await _protector.UnprotectAsync(Identity, stored, TestContext.Current.CancellationToken)).ShouldBe("the document of the customer");

        _availability.TurnOff(KeyValueProtection.Hyok);

        (await Should.ThrowAsync<ConflictException>(() => _protector.UnprotectAsync(Identity, stored, TestContext.Current.CancellationToken)))
            .ErrorCode.ShouldBe(ErrorCodes.FeatureNotOffered);
    }

    [Theory]
    [InlineData(KeyValueProtection.Hsm)]
    [InlineData(KeyValueProtection.Byok)]
    [InlineData(KeyValueProtection.Hyok)]
    public async Task Protect_ALevelTurnedOff_IsRefusedBeforeAnyKeyIsUsed(KeyValueProtection protection)
    {
        _availability.TurnOff(protection);

        (await Should.ThrowAsync<ConflictException>(() => _protector.ProtectAsync(Identity, protection, "s3cret", null, TestContext.Current.CancellationToken)))
            .ErrorCode.ShouldBe(ErrorCodes.FeatureNotOffered);

        _provider.Wraps.ShouldBe(0);
    }

    [Fact]
    public async Task TheOtherLevels_GoOn()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        _availability.TurnOff(KeyValueProtection.Hsm, KeyValueProtection.Byok, KeyValueProtection.Hyok);

        foreach (var protection in new[] { KeyValueProtection.Public, KeyValueProtection.Standard })
        {
            var stored = await _protector.ProtectAsync(Identity, protection, "value", null, cancellationToken);
            (await _protector.UnprotectAsync(Identity, stored, cancellationToken)).ShouldBe("value");
        }
    }

    private sealed class SwitchableAvailability : IDeploymentAvailability
    {
        public DeploymentAvailability Current { get; private set; } = new(new MachineAuthenticationOptions());

        public void TurnOff(params KeyValueProtection[] protections) => Current = new DeploymentAvailability(new MachineAuthenticationOptions(), protections);

        public ValueTask<DeploymentAvailability> GetForAsync(MachineCredentialKind kind, CancellationToken cancellationToken = default) => ValueTask.FromResult(Current);

        public ValueTask<DeploymentAvailability> GetForAsync(KeyValueProtection protection, CancellationToken cancellationToken = default) => ValueTask.FromResult(Current);
    }

    // Wraps a data key with an AES key of the test.
    private sealed class CountingProvider(KeyValueProtection protection) : IKeyEncryptionProvider
    {
        private readonly byte[] _key = RandomNumberGenerator.GetBytes(32);

        public KeyValueProtection Protection => protection;

        public int Wraps { get; private set; }

        public int Unwraps { get; private set; }

        public Task<WrappedDataKey> WrapAsync(KeyValueScope scope, KeyValuePolicy policy, ReadOnlyMemory<byte> dataKey, CancellationToken cancellationToken = default)
        {
            Wraps++;
            using var aes = Aes.Create();
            aes.Key = _key;
            return Task.FromResult(new WrappedDataKey("https://vault.test/keys/kek/1", "RSA-OAEP-256", aes.EncryptKeyWrapPadded(dataKey.Span)));
        }

        public Task<byte[]> UnwrapAsync(KeyValueScope scope, KeyValuePolicy policy, EncryptedValue value, CancellationToken cancellationToken = default)
        {
            Unwraps++;
            using var aes = Aes.Create();
            aes.Key = _key;
            return Task.FromResult(aes.DecryptKeyWrapPadded(System.Buffers.Text.Base64Url.DecodeFromChars(value.WrappedKey)));
        }

        public Task<ProtectionKeyInfo> EnsureKeyAsync(KeyValueScope scope, KeyValuePolicy policy, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ProtectionKeyInfo> GetKeyInfoAsync(KeyValueScope scope, KeyValuePolicy policy, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ProtectionKeyInfo> RotateAsync(KeyValueScope scope, KeyValuePolicy policy, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class NoPolicies : IKeyValuePolicyStore
    {
        public Task<KeyValuePolicy> GetAsync(string organization, string project, CancellationToken cancellationToken = default) => Task.FromResult(KeyValuePolicyDefaults.Create());

        public Task<KeyValuePolicy> GetCurrentAsync(string organization, string project, CancellationToken cancellationToken = default) => Task.FromResult(KeyValuePolicyDefaults.Create());

        public Task<KeyValueScope> GetScopeAsync(string organization, string project, CancellationToken cancellationToken = default) => Task.FromResult(new KeyValueScope(organization, project, Instance: null));

        public Task<KeyValuePolicy> SetAsync(string organization, string project, KeyValuePolicy policy, AccessCaller caller, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<IReadOnlyList<(string Organization, string Project, KeyValuePolicy Policy, KeyValueScope Scope)>> ListAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
