using TUnit.Core;

// In the root namespace like AreaAttribute, so a test writes [CertificateKinds] without a using.
namespace _42.Platform.Cli.AutomationTests;

// A test that enables the credential kind Certificate or CertificateAndApiKey, creates, renews or signs in with such a
// machine or a shared certificate, asks for such a machine in a project that doesn't enable the kind, or downloads the
// certificate of the authority: the category CertificateKinds. A deployment that turns these kinds off
// (MachineAuth:DisabledCredentialKinds, e.g. one without mTLS) refuses them and has no authority, so a run against it
// leaves these tests out with --treenode-filter "/**[Category!=CertificateKinds]".
public sealed class CertificateKindsAttribute() : CategoryAttribute(CliCategories.CertificateKinds);
