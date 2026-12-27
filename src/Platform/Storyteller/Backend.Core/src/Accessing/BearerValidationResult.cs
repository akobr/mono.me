using System.Security.Claims;

namespace _42.Platform.Storyteller.Accessing;

// Every machine names its CredentialKind: ClientCredentials for a token of an identity provider, which names no project,
// or Federated for a Storyteller token, with its Organization and Project. The bearer pipeline refuses a machine without a
// kind, because the kind decides whether the credentials must name the project of the route (424-241). Null for a user.
// Delegation is set only on users of an IUserTokenIssuerValidator (Storyteller user tokens), and the bearer pipeline
// honours it from there only.
public sealed record BearerValidationResult(
    IReadOnlyList<Claim> Claims,
    bool IsMachine,
    string? MachineId,
    MachineCredentialKind? CredentialKind = null,
    string? Organization = null,
    string? Project = null,
    BearerDelegation? Delegation = null);
