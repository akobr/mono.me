#nullable enable

using System;
using System.Buffers.Text;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using _42.Platform.Storyteller.KeyValues;
using _42.Platform.Storyteller.KeyValues.Protection;
using Azure;

namespace _42.Platform.Storyteller.Backend.CosmosDb.UnitTests;

/// <summary>
/// Stands in for the Key Vault providers: wraps data keys with an in-memory AES key per key version, counts the
/// calls, can rotate, and can play a vault that is throttling or a customer key that was revoked. As the eraser of a
/// purge it records the scopes and deletes nothing.
/// </summary>
internal sealed class FakeKeyEncryptionProvider : IKeyEncryptionProvider, IHsmBackendProvider, IKeyEncryptionKeyEraser
{
    private readonly ConcurrentQueue<KeyValueScope> _erasedScopes = new();

    private readonly byte[] _kek = RandomNumberGenerator.GetBytes(32);
    private readonly string _host;
    private string _keyName;
    private bool _keyExists = true;
    private int _version = 1;
    private int _wrapCount;
    private int _unwrapCount;
    private int _keyCallCount;

    public FakeKeyEncryptionProvider(KeyValueProtection protection = KeyValueProtection.Standard, string host = "fake.vault.local")
    {
        Protection = protection;
        _host = host;
        _keyName = $"kek-{protection.ToString().ToLowerInvariant()}";
    }

    public KeyValueProtection Protection { get; }

    public string KeyId => $"https://{_host}/keys/{_keyName}";

    public string CurrentVersion => _version.ToString();

    public int WrapCount => _wrapCount;

    public int UnwrapCount => _unwrapCount;

    // The calls that create the key or read its version: EnsureKeyAsync, GetKeyInfoAsync and RotateAsync.
    public int KeyCallCount => _keyCallCount;

    public bool IsUnavailable { get; set; }

    public bool IsRevoked { get; set; }

    // Runs before an unwrap, e.g. a rotation in the middle of a re-wrap.
    public Func<Task>? BeforeUnwrap { get; set; }

    // Thrown by GetKeyInfoAsync only, e.g. a vault call that times out after a write wrapped its data key.
    public Exception? KeyInfoFailure { get; set; }

    // Runs after EnsureKeyAsync, e.g. a policy that an Administrator saves during a check.
    public Func<Task>? AfterEnsure { get; set; }

    // Thrown by EnsureKeyAsync only, e.g. a vault that refuses to create the key.
    public Exception? EnsureFailure { get; set; }

    // The scopes a purge asked to delete the keys of.
    public IReadOnlyCollection<KeyValueScope> ErasedScopes => _erasedScopes.ToArray();

    public HsmBackend GetBackend(KeyValueScope scope) => HsmBackend.KeyVaultPremium;

    public string? GetKeyId(KeyValueScope scope) => KeyId;

    // The provider names its keys in another way from now on, as after a new KeyNamePrefix. As in Key Vault, the key of the
    // new name exists once something creates it, its version is one that no other key has, and the envelopes of the former
    // key still open.
    public void UseKeyName(string name)
    {
        _keyName = name;
        _keyExists = false;
        Interlocked.Increment(ref _version);
    }

    public Task<int> DeleteProjectKeysAsync(KeyValueScope scope, KeyValuePolicy? policy, CancellationToken cancellationToken = default)
    {
        _erasedScopes.Enqueue(scope);
        return Task.FromResult(0);
    }

    public async Task<ProtectionKeyInfo> EnsureKeyAsync(KeyValueScope scope, KeyValuePolicy policy, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _keyCallCount);
        ThrowWhenUnavailable();

        if (EnsureFailure is { } failure)
        {
            throw failure;
        }

        _keyExists = true;

        if (AfterEnsure is { } after)
        {
            await after();
        }

        return Info();
    }

    public Task<WrappedDataKey> WrapAsync(KeyValueScope scope, KeyValuePolicy policy, ReadOnlyMemory<byte> dataKey, CancellationToken cancellationToken = default)
    {
        ThrowWhenUnavailable();
        _keyExists = true;
        Interlocked.Increment(ref _wrapCount);

        var nonce = RandomNumberGenerator.GetBytes(12);
        var wrapped = new byte[12 + dataKey.Length + 16];
        nonce.CopyTo(wrapped, 0);

        var keyId = $"{KeyId}/{_version}";
        using var aes = new AesGcm(GetKey(keyId), 16);
        aes.Encrypt(nonce, dataKey.Span, wrapped.AsSpan(12, dataKey.Length), wrapped.AsSpan(12 + dataKey.Length, 16));

        return Task.FromResult(new WrappedDataKey(keyId, "RSA-OAEP-256", wrapped));
    }

    public async Task<byte[]> UnwrapAsync(KeyValueScope scope, KeyValuePolicy policy, EncryptedValue value, CancellationToken cancellationToken = default)
    {
        if (BeforeUnwrap is { } before)
        {
            await before();
        }

        ThrowWhenUnavailable();
        Interlocked.Increment(ref _unwrapCount);

        var wrapped = Base64Url.DecodeFromChars(value.WrappedKey);
        var dataKey = new byte[wrapped.Length - 28];

        // as in Key Vault, only the key and the version that the envelope names open it
        using var aes = new AesGcm(GetKey(value.KeyId), 16);
        aes.Decrypt(wrapped.AsSpan(0, 12), wrapped.AsSpan(12, dataKey.Length), wrapped.AsSpan(12 + dataKey.Length, 16), dataKey);

        return dataKey;
    }

    public Task<ProtectionKeyInfo> GetKeyInfoAsync(KeyValueScope scope, KeyValuePolicy policy, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _keyCallCount);
        ThrowWhenUnavailable();

        if (KeyInfoFailure is { } failure)
        {
            throw failure;
        }

        if (!_keyExists)
        {
            throw new RequestFailedException(404, $"A key with (name/id) {_keyName} was not found in this key vault.");
        }

        return Task.FromResult(Info());
    }

    public Task<ProtectionKeyInfo> RotateAsync(KeyValueScope scope, KeyValuePolicy policy, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _keyCallCount);
        ThrowWhenUnavailable();
        _keyExists = true;
        Interlocked.Increment(ref _version);
        return Task.FromResult(Info());
    }

    private byte[] GetKey(string keyId) => HMACSHA256.HashData(_kek, Encoding.UTF8.GetBytes(keyId));

    private ProtectionKeyInfo Info() => new()
    {
        KeyId = KeyId,
        CurrentKeyVersion = CurrentVersion,
        CheckedAt = DateTimeOffset.UtcNow,
    };

    private void ThrowWhenUnavailable()
    {
        if (IsRevoked)
        {
            throw KeyValueErrors.CustomerKeyUnavailable("the customer disabled the key");
        }

        if (IsUnavailable)
        {
            throw KeyValueErrors.KeyEncryptionUnavailable(Protection, TimeSpan.FromSeconds(5), new InvalidOperationException("throttled"));
        }
    }
}
