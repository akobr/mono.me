using _42.Platform.Storyteller.Accessing;

namespace _42.Platform.Storyteller.Api.Functions.UnitTests;

// The write consent service of a test. It holds the requests and the consents a test gives it and answers as the store
// does: a request to its own account only, a consent to its exact party only. It records every call, in order, or throws
// Failure, as the store does when Cosmos DB is not there.
internal sealed class RecordingWriteConsents : IWriteConsentService
{
    public const string Code = "482-915-037";

    public const string ConsentId = "0a1b2c3d4e5f";

    public static readonly DateTimeOffset Now = new(2026, 12, 28, 9, 30, 0, TimeSpan.Zero);

    // The client app of TestRequests.DelegatedUser asks for the project web of acme.
    public static readonly WriteConsentParty Party = new(TestRequests.UserId, TestRequests.ActorId, TestRequests.ClientId, "acme", "web");

    public List<string> Calls { get; } = [];

    public List<WriteConsentRequest> Requests { get; } = [];

    public List<WriteConsent> Consents { get; } = [];

    // Thrown by every call when set.
    public Exception? Failure { get; set; }

    // The request is gone when ApproveAsync reads it: somebody used it a moment before.
    public bool IsRequestUsedMeanwhile { get; set; }

    public AccessCaller? LastCaller { get; private set; }

    public static WriteConsentRequest Request(WriteConsentParty? party = null)
    {
        return new WriteConsentRequest { Code = Code, Party = party ?? Party, ExpiresAt = Now.AddMinutes(15) };
    }

    public static WriteConsent Consent(WriteConsentParty? party = null)
    {
        return new WriteConsent { Id = ConsentId, Party = party ?? Party, GivenAt = Now, ExpiresAt = Now.AddHours(24) };
    }

    // How Calls names a party.
    public static string Describe(WriteConsentParty party)
    {
        return $"{party.AccountId} {party.ActorId} {party.ClientId} {party.AccessPointKey}";
    }

    public Task<WriteConsentRequest> RequestAsync(WriteConsentParty party, CancellationToken cancellationToken = default)
    {
        Record($"request:{Describe(party)}");
        var request = Request(party);
        Requests.Add(request);
        return Task.FromResult(request);
    }

    public Task<WriteConsentRequest?> FindRequestAsync(string accountId, string code, CancellationToken cancellationToken = default)
    {
        Record($"lookup:{accountId}:{code}");
        return Task.FromResult(Requests.Find(request => request.Party.AccountId == accountId && request.Code == code));
    }

    public Task<WriteConsent?> ApproveAsync(string accountId, string code, TimeSpan validity, AccessCaller caller, CancellationToken cancellationToken = default)
    {
        Record($"approve:{accountId}:{code}:{validity.TotalHours}");
        LastCaller = caller;

        if (IsRequestUsedMeanwhile || Requests.Find(request => request.Party.AccountId == accountId && request.Code == code) is not { } waiting)
        {
            return Task.FromResult<WriteConsent?>(null);
        }

        return Task.FromResult<WriteConsent?>(Consent(waiting.Party) with { ExpiresAt = Now + validity });
    }

    public Task<IReadOnlyList<WriteConsent>> GetConsentsAsync(string accountId, CancellationToken cancellationToken = default)
    {
        Record($"list:{accountId}");
        return Task.FromResult<IReadOnlyList<WriteConsent>>(Consents.FindAll(consent => consent.Party.AccountId == accountId));
    }

    public Task<bool> RevokeAsync(string accountId, string consentId, AccessCaller caller, CancellationToken cancellationToken = default)
    {
        Record($"revoke:{accountId}:{consentId}");
        LastCaller = caller;
        return Task.FromResult(Consents.RemoveAll(consent => consent.Party.AccountId == accountId && consent.Id == consentId) > 0);
    }

    public Task<WriteConsent?> FindConsentAsync(WriteConsentParty party, CancellationToken cancellationToken = default)
    {
        Record($"consent:{Describe(party)}");
        return Task.FromResult(Consents.Find(consent => consent.Party == party));
    }

    private void Record(string call)
    {
        Calls.Add(call);

        if (Failure is not null)
        {
            throw Failure;
        }
    }
}
