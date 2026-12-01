using System;

namespace _42.Platform.Storyteller.Entities.Access;

// One acceptance of the agreements as AccountEntity.Agreements stores it. Point reads deserialize it with
// System.Text.Json, writes use the Cosmos serializer (Newtonsoft), so no member is required and the path and the
// capacity are strings: the account must read whatever an entry holds, as every role check reads it. An incomplete entry
// is left out of the account (AccessMappings.ToAgreements).
public record class AgreementAcceptanceEntity
{
    public string? CustomerLicenseVersion { get; init; }

    // None for a private person.
    public string? DataProcessingVersion { get; init; }

    public DateTimeOffset? AcceptedAt { get; init; }

    // Organization, Exhibition, SignIn or SwitchToBusiness (AgreementAcceptancePaths).
    public string? Path { get; init; }

    // Business or Consumer (AgreementSignUps); none on an entry written before the question, which reads as Business.
    public string? SignedUpAs { get; init; }

    // True on the acceptance of a sign-up; none where the age wasn't asked.
    public bool? AgeConfirmed { get; init; }
}
