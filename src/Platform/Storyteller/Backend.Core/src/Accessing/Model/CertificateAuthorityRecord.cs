namespace _42.Platform.Storyteller.Accessing.Model;

public record CertificateAuthorityRecord(
    byte[] CertificateData,
    byte[]? Pkcs12Data,
    string? KeyVaultKeyIdentifier,
    string Version)
{
    // An authority belongs to the kind that holds its private key. The local kinds share theirs.
    public bool BelongsTo(CertificateAuthorityKind kind)
    {
        return kind == CertificateAuthorityKind.KeyVault
            ? !string.IsNullOrEmpty(KeyVaultKeyIdentifier)
            : Pkcs12Data is { Length: > 0 };
    }
}
