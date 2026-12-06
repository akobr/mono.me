using Newtonsoft.Json;
using Newtonsoft.Json.Converters;

namespace _42.Platform.Storyteller.Accessing.Model;

[JsonConverter(typeof(StringEnumConverter))]
public enum CertificateRenewalOutcome
{
    Success,
    AlreadyRenewed,
    NotInRenewalWindow,
    NotFound,

    // The machine is refused as an unauthorized one (401, no body): a machine of a deleted project or organization.
    Refused,
}
