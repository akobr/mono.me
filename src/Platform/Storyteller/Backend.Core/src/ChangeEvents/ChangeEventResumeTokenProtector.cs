using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace _42.Platform.Storyteller.ChangeEvents;

// Seals the resume tokens of the watch (spec 424-49, section 7), so the value a client holds is opaque to it. A plain
// token would show its sequence, and a token moves over the events its caller's filters leave out, so a caller who may
// not see every event of a view (a machine restricted to an annotation, a machine without the scope of a kind) could
// count the changes it does not see and time them by asking with wait=0. Sealed with AES-GCM under the deployment's key
// (IChangeEventTokenKeyStore, created on first use) and a random nonce: two tokens of one position differ, every token
// has the same length for the same view, and a token cannot be made or changed by hand. The key is loaded once per
// instance.
public sealed class ChangeEventResumeTokenProtector
{
    public const int KeySize = 32;

    // Far above any sealed token of real names, so a value that cannot be one is refused before it is decoded.
    public const int MaxLength = 2_048;

    private const byte Version = 1;
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private const int HeaderSize = 1 + NonceSize + TagSize;

    // The plain token is padded to a multiple of this, so the length of a sealed token does not count the digits of its
    // sequence.
    private const int PaddingBlock = 32;

    private static readonly byte[] AssociatedData = Encoding.ASCII.GetBytes("42.Platform.Storyteller.ChangeEvents.ResumeToken.v1");

    private readonly IChangeEventTokenKeyStore _store;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private volatile byte[]? _key;

    public ChangeEventResumeTokenProtector(IChangeEventTokenKeyStore store)
    {
        _store = store;
    }

    public async Task<string> ProtectAsync(ChangeEventResumeToken token, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(token);

        var key = await GetKeyAsync(cancellationToken);
        var text = Encoding.ASCII.GetBytes(token.Format());

        // padded with zero bytes, which the base64url of the plain token never holds
        var plain = new byte[(text.Length + PaddingBlock - 1) / PaddingBlock * PaddingBlock];
        text.CopyTo(plain, 0);

        var bytes = new byte[HeaderSize + plain.Length];
        bytes[0] = Version;
        var nonce = bytes.AsSpan(1, NonceSize);
        RandomNumberGenerator.Fill(nonce);

        using var aes = new AesGcm(key, TagSize);
        aes.Encrypt(nonce, plain, bytes.AsSpan(HeaderSize), bytes.AsSpan(1 + NonceSize, TagSize), AssociatedData);
        return Base64Url.EncodeToString(bytes);
    }

    // Null for anything that is not a token this deployment sealed: not base64url, another version, changed, sealed
    // under another key (a deleted key), or a plain token.
    public async Task<ChangeEventResumeToken?> TryUnprotectAsync(string? value, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(value) || value.Length > MaxLength || !Base64Url.IsValid(value))
        {
            return null;
        }

        var bytes = Base64Url.DecodeFromChars(value);

        if (bytes.Length < HeaderSize + PaddingBlock || bytes[0] != Version || (bytes.Length - HeaderSize) % PaddingBlock != 0)
        {
            return null;
        }

        var key = await GetKeyAsync(cancellationToken);
        var cipher = bytes.AsSpan(HeaderSize);
        var plain = new byte[cipher.Length];

        try
        {
            using var aes = new AesGcm(key, TagSize);
            aes.Decrypt(bytes.AsSpan(1, NonceSize), cipher, bytes.AsSpan(1 + NonceSize, TagSize), plain, AssociatedData);
        }
        catch (CryptographicException)
        {
            return null;
        }

        var length = Array.IndexOf(plain, (byte)0);
        var text = Encoding.ASCII.GetString(plain, 0, length < 0 ? plain.Length : length);
        return ChangeEventResumeToken.TryParse(text, out var token) ? token : null;
    }

    // The stored key, or a new one when none is stored; another instance that stored one first wins.
    private async ValueTask<byte[]> GetKeyAsync(CancellationToken cancellationToken)
    {
        if (_key is { } key)
        {
            return key;
        }

        await _gate.WaitAsync(cancellationToken);

        try
        {
            if (_key is { } loaded)
            {
                return loaded;
            }

            var stored = await _store.GetAsync(cancellationToken);

            if (stored is null)
            {
                var created = RandomNumberGenerator.GetBytes(KeySize);
                stored = await _store.TryCreateAsync(created, cancellationToken)
                    ? created
                    : await _store.GetAsync(cancellationToken);
            }

            if (stored is not { Length: KeySize })
            {
                throw new InvalidOperationException($"The key of the resume tokens of change events is missing or is not {KeySize} bytes long.");
            }

            _key = stored;
            return stored;
        }
        finally
        {
            _gate.Release();
        }
    }
}
