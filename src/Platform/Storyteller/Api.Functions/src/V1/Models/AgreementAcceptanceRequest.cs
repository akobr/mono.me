namespace _42.Platform.Storyteller.Api.V1.Models;

// What the client showed the person and what they answered: the versions of the agreements (GET v1/access/agreements),
// whether they sign up as a business or as a private person, and that they are at least 18. The body of the acceptance
// and of the join of the exhibition; every member is optional, the route decides what it needs.
public record class AgreementAcceptanceRequest
{
    // Only the current versions are accepted; missing versions are outdated ones (409 AgreementVersionsOutdated).
    public string? CustomerLicenseVersion { get; init; }

    // Needed for a business; a private person accepts no DPA, so a version they send is not recorded.
    public string? DataProcessingVersion { get; init; }

    // Business or Consumer (AgreementSignUps), as written. A sign-up must say it (400 SignUpIncomplete); the acceptance of
    // an existing account takes the account's own without it.
    public string? SignedUpAs { get; init; }

    // A sign-up must confirm that the person is at least 18 (true, else 400 SignUpIncomplete); the acceptance of an
    // existing account doesn't read it.
    public bool? AgeConfirmed { get; init; }
}
