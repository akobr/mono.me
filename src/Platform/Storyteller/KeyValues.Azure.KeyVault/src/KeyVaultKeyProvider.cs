using System.Buffers.Text;
using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using _42.Platform.Storyteller.KeyValues.Protection;
using Azure;
using Azure.Security.KeyVault.Keys;
using Azure.Security.KeyVault.Keys.Cryptography;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace _42.Platform.Storyteller.KeyValues;

// The Standard and HSM levels: one RSA key per project in a vault of the platform, wrapping data keys with
// RSA-OAEP-256. Standard keys are software keys in a Standard vault; HSM keys are RSA-HSM keys in a Premium vault,
// or in the organization's own Managed HSM. The key name is derived from the project, so no state is needed to find it.
// The purge of a project deletes its keys (IKeyEncryptionKeyEraser): the vault keeps them soft-deleted for its retention.
public sealed class KeyVaultKeyProvider : IKeyEncryptionProvider, IHsmBackendProvider, IKeyEncryptionKeyEraser
{
    public const string WrapAlgorithmName = "RSA-OAEP-256";

    // The prefix the HSM keys had before they got one of their own (424-597): the names of the Standard level.
    public const string FormerHsmKeyNamePrefix = "kek-";

    private readonly KeyClient? _defaultClient;
    private readonly IReadOnlyDictionary<string, KeyClient> _organizationClients;
    private readonly KeyVaultKeyOptions _keyOptions;
    private readonly bool _emulator;
    private readonly SemaphoreSlim _throttler;
    private readonly ConcurrentDictionary<string, Lazy<Task<ProtectionKeyInfo>>> _ensuredKeys = new(StringComparer.Ordinal);
    private readonly ILogger<KeyVaultKeyProvider> _logger;

    public KeyVaultKeyProvider(
        KeyValueProtection protection,
        KeyClient? defaultClient,
        IReadOnlyDictionary<string, KeyClient> organizationClients,
        KeyVaultKeyOptions keyOptions,
        KeyValueProtectionOptions protectionOptions,
        ILogger<KeyVaultKeyProvider>? logger = null)
    {
        if (protection is not (KeyValueProtection.Standard or KeyValueProtection.Hsm))
        {
            throw new ArgumentOutOfRangeException(nameof(protection), protection, "The provider backs the Standard and Hsm levels.");
        }

        if (defaultClient is null && organizationClients.Count == 0)
        {
            throw new ArgumentException("At least one vault is needed.", nameof(defaultClient));
        }

        Protection = protection;
        _defaultClient = defaultClient;
        _organizationClients = organizationClients;
        _keyOptions = keyOptions ?? throw new ArgumentNullException(nameof(keyOptions));
        _emulator = protectionOptions.Emulator;
        _throttler = new SemaphoreSlim(Math.Max(1, protectionOptions.MaxConcurrentKeyOperations));
        _logger = logger ?? NullLogger<KeyVaultKeyProvider>.Instance;
    }

    public KeyValueProtection Protection { get; }

    // Lowkey Vault has no HSM-protected keys; in emulator mode the HSM level uses software keys too.
    public bool HardwareProtected => Protection == KeyValueProtection.Hsm && !_emulator;

    public static KeyVaultKeyProvider CreateStandard(KeyClient client, IOptions<KeyValueOptions> options, ILogger<KeyVaultKeyProvider>? logger = null)
    {
        return new KeyVaultKeyProvider(
            KeyValueProtection.Standard,
            client,
            new Dictionary<string, KeyClient>(StringComparer.OrdinalIgnoreCase),
            options.Value.Protection.Standard,
            options.Value.Protection,
            logger);
    }

    public static KeyVaultKeyProvider CreateHsm(KeyClient? premiumClient, IReadOnlyDictionary<string, KeyClient> managedHsms, IOptions<KeyValueOptions> options, ILogger<KeyVaultKeyProvider>? logger = null)
    {
        return new KeyVaultKeyProvider(
            KeyValueProtection.Hsm,
            premiumClient,
            managedHsms,
            options.Value.Protection.Hsm,
            options.Value.Protection,
            logger);
    }

    // {prefix}{32 hex characters of SHA-256("{organization}/{project}/{instance}")}: valid for Key Vault, and stable per
    // project instance, so a project created again under a purged name never meets its predecessor's soft-deleted key.
    // A project created before instances keeps the name of "{organization}/{project}".
    public static string GetKeyName(string keyNamePrefix, KeyValueScope scope)
    {
        ArgumentNullException.ThrowIfNull(scope);
        var source = string.IsNullOrEmpty(scope.Instance)
            ? $"{scope.Organization}/{scope.Project}"
            : $"{scope.Organization}/{scope.Project}/{scope.Instance}";
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(source));
        return $"{keyNamePrefix}{Convert.ToHexStringLower(hash)[..32]}";
    }

    public HsmBackend GetBackend(KeyValueScope scope)
    {
        return _organizationClients.ContainsKey(scope.Organization) ? HsmBackend.ManagedHsm : HsmBackend.KeyVaultPremium;
    }

    public Task<ProtectionKeyInfo> EnsureKeyAsync(KeyValueScope scope, KeyValuePolicy policy, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);
        var client = GetClient(scope);
        var name = GetKeyName(_keyOptions.KeyNamePrefix, scope);
        var cacheKey = GetCacheKey(client, name);
        // the creation is shared by every caller, so it runs without a caller's token; a cancelled caller only stops waiting
        var lazy = _ensuredKeys.GetOrAdd(cacheKey, _ => new Lazy<Task<ProtectionKeyInfo>>(() => CreateIfMissingAsync(client, name, CancellationToken.None)));

        return Awaited(lazy, cacheKey);

        async Task<ProtectionKeyInfo> Awaited(Lazy<Task<ProtectionKeyInfo>> pending, string key)
        {
            try
            {
                return await pending.Value.WaitAsync(cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // this caller gave up; the shared creation goes on for the others
                throw;
            }
            catch
            {
                // a failed creation is retried by the next caller
                _ensuredKeys.TryRemove(key, out _);
                throw;
            }
        }
    }

    public async Task<WrappedDataKey> WrapAsync(KeyValueScope scope, KeyValuePolicy policy, ReadOnlyMemory<byte> dataKey, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);
        var ensured = await EnsureKeyAsync(scope, policy, cancellationToken);
        var client = GetClient(scope);
        var name = GetKeyName(_keyOptions.KeyNamePrefix, scope);

        // without a version the latest one is used, and the result carries the versioned key id
        var cryptography = client.GetCryptographyClient(name);
        var result = await RunAsync(() => cryptography.WrapKeyAsync(KeyWrapAlgorithm.RsaOaep256, dataKey.ToArray(), cancellationToken), cancellationToken);
        await EnsureExpectedVersionAsync(client, name, ensured, result.KeyId, cancellationToken);

        return new WrappedDataKey(result.KeyId, WrapAlgorithmName, result.EncryptedKey);
    }

    public async Task<byte[]> UnwrapAsync(KeyValueScope scope, KeyValuePolicy policy, EncryptedValue value, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(value);

        if (!string.Equals(value.Algorithm, WrapAlgorithmName, StringComparison.Ordinal))
        {
            throw new KeyValueIntegrityException($"The data key was wrapped with '{value.Algorithm}', which the {Protection} level does not use.");
        }

        var client = GetClient(scope);
        var identifier = new KeyVaultKeyIdentifier(new Uri(value.KeyId));

        if (!string.Equals(identifier.VaultUri.Host, client.VaultUri.Host, StringComparison.OrdinalIgnoreCase))
        {
            throw new KeyValueIntegrityException($"The data key was wrapped by a key of vault '{identifier.VaultUri.Host}', not of the configured vault.");
        }

        var cryptography = client.GetCryptographyClient(identifier.Name, identifier.Version);
        var result = await RunAsync(
            () => cryptography.UnwrapKeyAsync(KeyWrapAlgorithm.RsaOaep256, Base64Url.DecodeFromChars(value.WrappedKey), cancellationToken),
            cancellationToken);

        return result.Key;
    }

    public async Task<ProtectionKeyInfo> GetKeyInfoAsync(KeyValueScope scope, KeyValuePolicy policy, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);
        var client = GetClient(scope);
        var name = GetKeyName(_keyOptions.KeyNamePrefix, scope);
        var key = await RunAsync(() => client.GetKeyAsync(name, cancellationToken: cancellationToken), cancellationToken);
        EnsureExpectedType(client, key.Value);
        return ToInfo(client, key.Value);
    }

    public string? GetKeyId(KeyValueScope scope)
    {
        ArgumentNullException.ThrowIfNull(scope);
        return TryGetClient(scope) is { } client ? ToKeyId(client, GetKeyName(_keyOptions.KeyNamePrefix, scope)) : null;
    }

    public async Task<ProtectionKeyInfo> RotateAsync(KeyValueScope scope, KeyValuePolicy policy, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);
        await EnsureKeyAsync(scope, policy, cancellationToken);
        var client = GetClient(scope);
        var name = GetKeyName(_keyOptions.KeyNamePrefix, scope);
        var rotated = await RunAsync(() => client.RotateKeyAsync(name, cancellationToken), cancellationToken);
        EnsureExpectedType(client, rotated.Value);
        _logger.LogInformation("Rotated the {Protection} key-encryption key {KeyName} to version {Version}", Protection, name, rotated.Value.Properties.Version);
        return ToInfo(client, rotated.Value);
    }

    // Deletes the project's keys at this level: the keys its policy recorded (policy.Standard, policy.Hsm.Key) when they
    // live in a vault of this provider, and the names derived from the scope, with and without its instance, on the
    // scope's vault (the organization's Managed HSM when it has one). The HSM level also deletes the names it used before
    // it had a prefix of its own; in a vault shared with the Standard level these are that level's keys, which the purge
    // deletes too. Each vault and name once; a key that is gone already (404) or being deleted (409) is not counted. The
    // customer's key of Byok is never deleted. Deleting starts the soft delete only; the vault's purge protection keeps
    // the key recoverable for its retention.
    public async Task<int> DeleteProjectKeysAsync(KeyValueScope scope, KeyValuePolicy? policy, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scope);

        var customerKey = TryParseKeyId(policy?.Byok?.KeyUri);
        var candidates = new List<(KeyClient Client, string Name)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Add(KeyClient client, string name)
        {
            if (customerKey is { } byok
                && string.Equals(byok.Host, client.VaultUri.Host, StringComparison.OrdinalIgnoreCase)
                && string.Equals(byok.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            if (seen.Add($"{client.VaultUri.Host}|{name}"))
            {
                candidates.Add((client, name));
            }
        }

        foreach (var recorded in new[] { policy?.Standard?.KeyId, policy?.Hsm?.Key?.KeyId })
        {
            if (TryParseKeyId(recorded) is { } key && FindClient(key.Host) is { } owner)
            {
                Add(owner, key.Name);
            }
        }

        if (TryGetClient(scope) is { } client)
        {
            string[] prefixes = Protection == KeyValueProtection.Hsm
                ? [_keyOptions.KeyNamePrefix, FormerHsmKeyNamePrefix]
                : [_keyOptions.KeyNamePrefix];

            foreach (var prefix in prefixes)
            {
                Add(client, GetKeyName(prefix, scope));
                Add(client, GetKeyName(prefix, scope with { Instance = null }));
            }
        }

        var deleted = 0;

        foreach (var (owner, name) in candidates)
        {
            var cacheKey = GetCacheKey(owner, name);
            _ensuredKeys.TryRemove(cacheKey, out _);

            try
            {
                await RunAsync(() => owner.StartDeleteKeyAsync(name, cancellationToken), cancellationToken);
                deleted++;
                _logger.LogInformation("Deleted the {Protection} key-encryption key {KeyName} in {Vault}", Protection, name, owner.VaultUri.Host);
            }
            catch (RequestFailedException exception) when (exception.Status is 404 or 409)
            {
                // deleted already, or its delete is in progress
            }
            finally
            {
                // an ensure that ran meanwhile must not keep the deleted key as ensured
                _ensuredKeys.TryRemove(cacheKey, out _);
            }
        }

        return deleted;
    }

    private static (string Host, string Name)? TryParseKeyId(string? keyId)
    {
        if (string.IsNullOrWhiteSpace(keyId) || !Uri.TryCreate(keyId, UriKind.Absolute, out var uri))
        {
            return null;
        }

        try
        {
            var identifier = new KeyVaultKeyIdentifier(uri);
            return (identifier.VaultUri.Host, identifier.Name);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static string GetCacheKey(KeyClient client, string name) => $"{client.VaultUri}|{name}";

    private static string ToKeyId(KeyClient client, string name) => new Uri(client.VaultUri, $"keys/{name}").ToString();

    private static TimeSpan? GetRetryAfter(RequestFailedException exception)
    {
        var response = exception.GetRawResponse();

        if (response is not null
            && response.Headers.TryGetValue("Retry-After", out var value)
            && int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var seconds))
        {
            return TimeSpan.FromSeconds(seconds);
        }

        return null;
    }

    // The client of the scope's vault, or null when this provider has none for it.
    private KeyClient? TryGetClient(KeyValueScope scope)
    {
        return _organizationClients.TryGetValue(scope.Organization, out var dedicated) ? dedicated : _defaultClient;
    }

    // The client of a vault of this provider by its host.
    private KeyClient? FindClient(string host)
    {
        if (_defaultClient is not null && string.Equals(_defaultClient.VaultUri.Host, host, StringComparison.OrdinalIgnoreCase))
        {
            return _defaultClient;
        }

        return _organizationClients.Values.FirstOrDefault(client => string.Equals(client.VaultUri.Host, host, StringComparison.OrdinalIgnoreCase));
    }

    private KeyClient GetClient(KeyValueScope scope)
    {
        if (_organizationClients.TryGetValue(scope.Organization, out var dedicated))
        {
            return dedicated;
        }

        return _defaultClient ?? throw KeyValueErrors.ProtectionNotConfigured(Protection);
    }

    private ProtectionKeyInfo ToInfo(KeyClient client, KeyVaultKey key)
    {
        var created = key.Properties.CreatedOn ?? DateTimeOffset.UtcNow;

        return new ProtectionKeyInfo
        {
            KeyId = ToKeyId(client, key.Name),
            CurrentKeyVersion = key.Properties.Version,
            NextRotationAt = created + _keyOptions.RotationInterval,
            CheckedAt = DateTimeOffset.UtcNow,
        };
    }

    private async Task<ProtectionKeyInfo> CreateIfMissingAsync(KeyClient client, string name, CancellationToken cancellationToken)
    {
        try
        {
            var existing = await RunAsync(() => client.GetKeyAsync(name, cancellationToken: cancellationToken), cancellationToken);
            EnsureExpectedType(client, existing.Value);
            return ToInfo(client, existing.Value);
        }
        catch (RequestFailedException exception) when (exception.Status == 404)
        {
            // created below
        }

        var options = new CreateRsaKeyOptions(name, HardwareProtected)
        {
            KeySize = _keyOptions.KeySize,
            KeyOperations = { KeyOperation.WrapKey, KeyOperation.UnwrapKey },
        };

        if (_emulator)
        {
            // Lowkey Vault checks the decrypt operation on unwrap; Key Vault itself needs unwrapKey only
            options.KeyOperations.Add(KeyOperation.Encrypt);
            options.KeyOperations.Add(KeyOperation.Decrypt);
        }

        Response<KeyVaultKey> created;

        try
        {
            created = await RunAsync(() => client.CreateRsaKeyAsync(options, cancellationToken), cancellationToken);
        }
        catch (RequestFailedException exception) when (exception.Status == 409)
        {
            // ObjectIsDeletedButRecoverable: a key of the name was deleted and the vault keeps it recoverable (purge
            // protection). A project created again under a purged name has another instance and so another key name; this
            // happens to a project created before instances, or a key an operator deleted.
            throw new ConflictException(
                $"The vault refused to create the {Protection} key-encryption key {name}: a deleted key of that name is still recoverable in the vault {client.VaultUri.Host}. An operator can recover the key; the name is free once the vault's soft-delete retention has passed.",
                ErrorCodes.Conflict);
        }

        // the platform of an HSM key: 2 is the one validated for FIPS 140-3 Level 3
        _logger.LogInformation(
            "Created the {Protection} key-encryption key {KeyName} in {Vault}: type {KeyType}, HSM platform {HsmPlatform}",
            Protection,
            name,
            client.VaultUri,
            created.Value.KeyType,
            created.Value.Properties.HsmPlatform ?? "none");
        EnsureExpectedType(client, created.Value);
        await TrySetRotationPolicyAsync(client, name, cancellationToken);
        return ToInfo(client, created.Value);
    }

    // An HSM key must live in a hardware module. Whatever else has the level's key name (a key that an operator made, one
    // of another level in the same vault) is refused, so no secret is locked with it; what it locked before still opens,
    // because UnwrapAsync doesn't check. The key is forgotten as ensured, so the next write asks the vault again.
    private void EnsureExpectedType(KeyClient client, KeyVaultKey key)
    {
        if (!HardwareProtected || key.KeyType == KeyType.RsaHsm)
        {
            return;
        }

        _ensuredKeys.TryRemove(GetCacheKey(client, key.Name), out _);
        _logger.LogError(
            "The {Protection} key-encryption key {KeyName} in {Vault} is refused: version {Version} has the type {KeyType}, not {ExpectedKeyType}",
            Protection,
            key.Name,
            client.VaultUri,
            key.Properties.Version,
            key.KeyType,
            KeyType.RsaHsm);
        throw KeyValueErrors.KeyNotHardwareProtected();
    }

    // The vault wraps with the newest version, which can be newer than the checked one: a rotation, or a version that
    // somebody added under the name. Such a version is read and checked once, before anything it wrapped is used.
    private async Task EnsureExpectedVersionAsync(KeyClient client, string name, ProtectionKeyInfo ensured, string usedKeyId, CancellationToken cancellationToken)
    {
        if (!HardwareProtected)
        {
            return;
        }

        var version = new KeyVaultKeyIdentifier(new Uri(usedKeyId)).Version;

        if (string.Equals(version, ensured.CurrentKeyVersion, StringComparison.Ordinal))
        {
            return;
        }

        var used = await RunAsync(() => client.GetKeyAsync(name, version, cancellationToken), cancellationToken);
        EnsureExpectedType(client, used.Value);

        // the checked version from now on; a key that the purge or a failed check removed meanwhile stays removed
        var cacheKey = GetCacheKey(client, name);

        if (_ensuredKeys.TryGetValue(cacheKey, out var current))
        {
            _ensuredKeys.TryUpdate(cacheKey, new Lazy<Task<ProtectionKeyInfo>>(Task.FromResult(ToInfo(client, used.Value))), current);
        }
    }

    private async Task TrySetRotationPolicyAsync(KeyClient client, string name, CancellationToken cancellationToken)
    {
        var days = Math.Max(1, (int)_keyOptions.RotationInterval.TotalDays);
        var policy = new KeyRotationPolicy
        {
            LifetimeActions =
            {
                new KeyRotationLifetimeAction(KeyRotationPolicyAction.Rotate) { TimeAfterCreate = $"P{days}D" },
            },
        };

        try
        {
            await RunAsync(() => client.UpdateKeyRotationPolicyAsync(name, policy, cancellationToken), cancellationToken);
        }
        catch (Exception exception) when (exception is RequestFailedException or StorytellerException)
        {
            // the maintenance run rotates on its own schedule when the vault refuses the policy
            _logger.LogWarning(exception, "Could not set the rotation policy of the key-encryption key {KeyName}", name);
        }
    }

    private async Task<T> RunAsync<T>(Func<Task<T>> operation, CancellationToken cancellationToken)
    {
        await _throttler.WaitAsync(cancellationToken);

        try
        {
            return await operation();
        }
        catch (RequestFailedException exception) when (exception.Status == 429 || exception.Status >= 500)
        {
            throw KeyValueErrors.KeyEncryptionUnavailable(Protection, GetRetryAfter(exception), exception);
        }
        finally
        {
            _throttler.Release();
        }
    }
}
