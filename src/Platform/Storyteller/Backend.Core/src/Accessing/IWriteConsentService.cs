namespace _42.Platform.Storyteller.Accessing;

// The write consents of the persons: a client app asks through its actor, the person approves, sees and revokes in a
// direct call. The service checks no role; its callers do.
public interface IWriteConsentService
{
    // The waiting request of the party. One that waits already keeps its code and lives on from now.
    Task<WriteConsentRequest> RequestAsync(WriteConsentParty party, CancellationToken cancellationToken = default);

    // The waiting request of the account with the code; null when there is none, whoever else has one with it.
    Task<WriteConsentRequest?> FindRequestAsync(string accountId, string code, CancellationToken cancellationToken = default);

    // Gives the consent the request asks for, in place of an earlier one of the same party, and records it. The request is
    // used up. Null when no request of the account waits with the code. Throws TargetDeletedException for a deleted project.
    Task<WriteConsent?> ApproveAsync(string accountId, string code, TimeSpan validity, AccessCaller caller, CancellationToken cancellationToken = default);

    // The consents of the account that have not ended, the newest first.
    Task<IReadOnlyList<WriteConsent>> GetConsentsAsync(string accountId, CancellationToken cancellationToken = default);

    // Takes the consent back and records it. False when the account has no such consent.
    Task<bool> RevokeAsync(string accountId, string consentId, AccessCaller caller, CancellationToken cancellationToken = default);

    // The consent by which the party may write now; null when there is none, it has ended, or it was given for an earlier
    // project of the same name. Never cached, so a revoked consent stops the writes as soon as the read sees the revoke
    // (Session consistency: at once or a moment later on another instance); an error of the storage throws.
    Task<WriteConsent?> FindConsentAsync(WriteConsentParty party, CancellationToken cancellationToken = default);
}
