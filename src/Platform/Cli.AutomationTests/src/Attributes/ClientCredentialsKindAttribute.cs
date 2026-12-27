using TUnit.Core;

// In the root namespace like AreaAttribute, so a test writes [ClientCredentialsKind] without a using.
namespace _42.Platform.Cli.AutomationTests;

// A test that enables the credential kind ClientCredentials, or creates or signs in with such a machine: the category
// ClientCredentialsKind. A deployment that turns the kind off (MachineAuth:DisabledCredentialKinds), as production does,
// refuses it, so a run against it leaves these tests out with --treenode-filter "/**[Category!=ClientCredentialsKind]";
// with [CertificateKinds] too: "/**[(Category!=CertificateKinds)&(Category!=ClientCredentialsKind)]".
public sealed class ClientCredentialsKindAttribute() : CategoryAttribute(CliCategories.ClientCredentialsKind);
