using System.Text;
using _42.Platform.Storyteller.KeyValues;
using _42.Platform.Storyteller.KeyValues.Protection;

namespace _42.Platform.Storyteller.Backend.Core.UnitTests.ChangeEvents;

// A protector of the server levels the deployment has keys for: the value is kept reversed and bound to its identity, so a
// value read back under another identity fails as an envelope would. Records every call.
internal sealed class FakeValueProtector : IValueProtector
{
    public HashSet<KeyValueProtection> Configured { get; } = [KeyValueProtection.Standard, KeyValueProtection.Hsm, KeyValueProtection.Byok];

    public List<(KeyValueIdentity Identity, KeyValueProtection Protection)> Protected { get; } = [];

    public List<KeyValueIdentity> Unprotected { get; } = [];

    public Task<StoredValue> ProtectAsync(KeyValueIdentity identity, KeyValueProtection protection, string value, string? contentType, CancellationToken cancellationToken = default)
    {
        if (!Configured.Contains(protection))
        {
            throw KeyValueErrors.ProtectionNotConfigured(protection);
        }

        Protected.Add((identity, protection));
        return Task.FromResult(new StoredValue
        {
            Protection = protection,
            ContentType = contentType,
            Length = Encoding.UTF8.GetByteCount(value),
            Encrypted = new EncryptedValue
            {
                KeyId = $"https://fake.vault.local/keys/{protection}",
                Algorithm = "RSA-OAEP-256",
                WrappedKey = Bind(identity),
                Nonce = "nonce",
                Ciphertext = new string(value.Reverse().ToArray()),
            },
        });
    }

    public Task<string> UnprotectAsync(KeyValueIdentity identity, StoredValue value, CancellationToken cancellationToken = default)
    {
        Unprotected.Add(identity);
        var encrypted = value.Encrypted ?? throw new KeyValueIntegrityException("No ciphertext.");

        if (encrypted.WrappedKey != Bind(identity))
        {
            throw new KeyValueIntegrityException($"The value is bound to {encrypted.WrappedKey}, not to {Bind(identity)}.");
        }

        return Task.FromResult(new string(encrypted.Ciphertext.Reverse().ToArray()));
    }

    private static string Bind(KeyValueIdentity identity) => $"{identity.Organization}|{identity.Project}|{identity.View}|{identity.Key}|{identity.Version}";
}
