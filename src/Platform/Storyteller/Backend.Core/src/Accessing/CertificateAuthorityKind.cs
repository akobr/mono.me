namespace _42.Platform.Storyteller.Accessing;

// Where the private key of the machine certificate authority is (MachineAuth:Authority:Kind).
public enum CertificateAuthorityKind
{
    // In the database, readable by everybody who reads it or a backup. For development only.
    Cosmos,

    // A local key as well, in the store the host registers. For development only.
    Configuration,

    // In Azure Key Vault, which signs with it and never gives it out.
    KeyVault,
}
