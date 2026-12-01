using System;
using Newtonsoft.Json;

namespace _42.Platform.Storyteller;

// One acceptance of the Customer License Agreement and the Data Processing Agreement by an account: the versions, when,
// and how (docs/Platform/Storyteller/access.md#agreements). The OpenAPI document takes required from Newtonsoft, so the
// generated types have both names.
public record class AgreementAcceptance
{
    [JsonProperty(Required = Required.Always)]
    public required string CustomerLicenseVersion { get; init; }

    [JsonProperty(Required = Required.Always)]
    public required string DataProcessingVersion { get; init; }

    [JsonProperty(Required = Required.Always)]
    public required DateTimeOffset AcceptedAt { get; init; }

    // Organization, Exhibition or SignIn (AgreementAcceptancePaths). A string, not an enum: an older API that meets a
    // value it doesn't know still reads the account, which every role check reads.
    [JsonProperty(Required = Required.Always)]
    public required string Path { get; init; }
}
