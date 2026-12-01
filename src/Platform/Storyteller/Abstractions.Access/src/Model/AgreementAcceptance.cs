using System;
using Newtonsoft.Json;

namespace _42.Platform.Storyteller;

// One acceptance of the agreements by an account: the versions, when, how, and in which capacity
// (docs/Platform/Storyteller/access.md#agreements). The OpenAPI document takes required from Newtonsoft, so the
// generated types have both names.
public record class AgreementAcceptance
{
    [JsonProperty(Required = Required.Always)]
    public required string CustomerLicenseVersion { get; init; }

    // Null for a private person (SignedUpAs Consumer), who doesn't accept the Data Processing Agreement.
    public string? DataProcessingVersion { get; init; }

    [JsonProperty(Required = Required.Always)]
    public required DateTimeOffset AcceptedAt { get; init; }

    // Organization, Exhibition, SignIn or SwitchToBusiness (AgreementAcceptancePaths). A string, not an enum: an older
    // API that meets a value it doesn't know still reads the account, which every role check reads.
    [JsonProperty(Required = Required.Always)]
    public required string Path { get; init; }

    // Business or Consumer (AgreementSignUps): the capacity in which the agreements were accepted. An entry stored before
    // the question existed accepted the Data Processing Agreement, and reads as Business.
    [JsonProperty(Required = Required.Always)]
    public required string SignedUpAs { get; init; }

    // True on the acceptance of a sign-up, which asks whether the person is at least 18; null where the age wasn't asked.
    public bool? AgeConfirmed { get; init; }
}
