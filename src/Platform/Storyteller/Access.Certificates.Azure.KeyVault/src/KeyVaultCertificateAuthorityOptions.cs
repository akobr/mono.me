namespace _42.Platform.Storyteller;

// The key of the certificate authority while MachineAuth:Authority:Kind is KeyVault.
public class KeyVaultCertificateAuthorityOptions
{
    public const string SectionName = "MachineAuth:Authority:KeyVault";

    // The name of the vault in the section AzureKeyVaults, which has its address.
    public string VaultName { get; set; } = "default";

    public string KeyName { get; set; } = "storyteller-machine-ca";
}
