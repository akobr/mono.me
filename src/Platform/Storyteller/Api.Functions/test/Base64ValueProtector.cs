using System.Text;

using _42.Platform.Storyteller.KeyValues.Protection;

namespace _42.Platform.Storyteller.Api.Functions.UnitTests;

// Keeps a value as base64, bound to nothing: the handlers never show a stored value, which is what the tests check.
internal sealed class Base64ValueProtector : IValueProtector
{
    public int Calls { get; private set; }

    public Task<StoredValue> ProtectAsync(KeyValueIdentity identity, KeyValueProtection protection, string value, string? contentType, CancellationToken cancellationToken = default)
    {
        Calls++;
        return Task.FromResult(new StoredValue
        {
            Protection = protection,
            Length = value.Length,
            Encrypted = new EncryptedValue
            {
                KeyId = "https://fake.vault.local/keys/kek",
                Algorithm = "RSA-OAEP-256",
                WrappedKey = "key",
                Nonce = "nonce",
                Ciphertext = Convert.ToBase64String(Encoding.UTF8.GetBytes(value)),
            },
        });
    }

    public Task<string> UnprotectAsync(KeyValueIdentity identity, StoredValue value, CancellationToken cancellationToken = default)
    {
        Calls++;
        return Task.FromResult(Encoding.UTF8.GetString(Convert.FromBase64String(value.Encrypted!.Ciphertext)));
    }
}
