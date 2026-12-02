using Newtonsoft.Json;

namespace _42.Platform.Storyteller.Api.V1.Models;

// The agreements a deployment asks its users to accept (section Legal): the current Customer License Agreement and Data
// Processing Agreement, and the privacy policy the clients link for a private person. The OpenAPI document takes
// required from Newtonsoft, so the generated types have both names.
public record class CurrentAgreements
{
    [JsonProperty(Required = Required.Always)]
    public required AgreementDocument CustomerLicense { get; init; }

    [JsonProperty(Required = Required.Always)]
    public required AgreementDocument DataProcessing { get; init; }

    // Where to read the privacy policy, when the deployment sets it (Legal:PrivacyPolicyUrl). Linked, not accepted: it
    // has no version.
    public string? PrivacyPolicyUrl { get; init; }
}
