namespace _42.Platform.Storyteller.Api;

public class FunctionContextItemKeys
{
    public const string CachedClaims = nameof(CachedClaims);
    public const string MachineIdentity = nameof(MachineIdentity);

    // The MachineCredentialKind a machine identity was proven with, when it came from a bearer token.
    public const string MachineCredentialKind = nameof(MachineCredentialKind);

    // The organization and project the credentials of a machine were issued for: an API key or a certificate
    // (MachineAuthenticationMiddleware), or the Storyteller token of a Federated machine (BearerAuthenticationMiddleware).
    // Every machine identity has them except one of an identity provider's client-credentials token, which names no project
    // (MachineCredentialScope).
    public const string MachineOrganization = nameof(MachineOrganization);
    public const string MachineProject = nameof(MachineProject);
    public const string PresentingCertificateThumbprint = nameof(PresentingCertificateThumbprint);

    // The stored MachineAccess of a machine identity, read once by the access check of the request; the secret rights
    // and the view transfer reuse it.
    public const string StoredMachine = nameof(StoredMachine);

    // The actor that acts for the user of a Storyteller user token (its act.sub, a string), and the token's restrictions
    // plus those of the actor's current settings (ActorRestrictions, an IReadOnlyList<string>). Set only from the
    // Delegation of the Storyteller token validator, never from claims.
    public const string DelegatedActor = nameof(DelegatedActor);
    public const string DelegatedRestrictions = nameof(DelegatedRestrictions);

    // The client app the person used with the actor (the token's subject_client_id, a string), set only when the
    // Delegation names one; the same source as DelegatedActor.
    public const string DelegatedClient = nameof(DelegatedClient);

    // How recent the sign-in of a user is (a SignInRecency), judged by the bearer middleware against Auth:StepUp for every
    // user it stores, never for a machine.
    public const string SignInRecency = nameof(SignInRecency);

    // The deletion state of the organization and project the access check of the request read (with the stamps of the
    // project's views), so the check of a view (EnsureViewActiveAsync) needs no second read.
    public const string DeletionState = nameof(DeletionState);
}
