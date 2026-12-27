using _42.Platform.Storyteller.Sdk.Credentials;

namespace _42.Platform.Storyteller.Api.OwnConfiguration;

// What the API's own configuration takes, and as whom (OwnConfigurationEntryPoint.Plan). Key: STORYTELLER_KEY as set;
// Credential: null without one (a Debug build reads as the actor System) or for variables that describe none well.
internal sealed record OwnConfigurationPlan(
    string? Key,
    IReadOnlyList<string> Sections,
    bool ExhibitionLeftOut,
    StorytellerCredentialKind? Credential,
    bool IsDevelopment)
{
    // A credential other than Federated (a long-lived secret: a key, a client secret, a certificate, a token file),
    // outside Development: a deployment reads as its Federated machine.
    public bool IsNotFederatedOutsideDevelopment => !IsDevelopment && Credential is { } kind && kind != StorytellerCredentialKind.Federated;

    // The kind of the machine the API reads as, which it must not turn off for itself; null without a credential. A token
    // file holds a token of the identity provider, as client credentials do.
    public MachineCredentialKind? MachineKind => Credential switch
    {
        null => null,
        StorytellerCredentialKind.ApiKey => MachineCredentialKind.ApiKey,
        StorytellerCredentialKind.Certificate => MachineCredentialKind.Certificate,
        StorytellerCredentialKind.CertificateAndApiKey => MachineCredentialKind.CertificateAndApiKey,
        StorytellerCredentialKind.Federated => MachineCredentialKind.Federated,
        _ => MachineCredentialKind.ClientCredentials,
    };
}
