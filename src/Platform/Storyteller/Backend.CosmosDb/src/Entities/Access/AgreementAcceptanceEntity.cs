using System;

namespace _42.Platform.Storyteller.Entities.Access;

// One acceptance of the agreements as AccountEntity.Agreements stores it. Point reads deserialize it with
// System.Text.Json, writes use the Cosmos serializer (Newtonsoft), so no member is required and the path is a string:
// the account must read whatever an entry holds, as every role check reads it. An incomplete entry is left out of the
// account (AccessMappings.ToAccount).
public record class AgreementAcceptanceEntity
{
    public string? CustomerLicenseVersion { get; init; }

    public string? DataProcessingVersion { get; init; }

    public DateTimeOffset? AcceptedAt { get; init; }

    // Organization, Exhibition or SignIn (AgreementAcceptancePaths).
    public string? Path { get; init; }
}
