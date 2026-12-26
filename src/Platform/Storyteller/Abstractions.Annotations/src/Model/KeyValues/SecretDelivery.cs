using Newtonsoft.Json;
using Newtonsoft.Json.Converters;

namespace _42.Platform.Storyteller;

// Which machines a project can limit its secrets to ("Only these machines get secrets").
[JsonConverter(typeof(StringEnumConverter))]
public enum SecretDeliveryKind
{
    // Machines that present an mTLS certificate: the credential kinds Certificate and CertificateAndApiKey.
    Certificate = 0,

    // Federated machines, which hold no long-lived secret.
    Federated,
}

[JsonConverter(typeof(StringEnumConverter))]
public enum SecretDeliveryAvailability
{
    Available = 0,

    // The deployment offers a machine credential kind for it, but the project enables none.
    NotEnabledInProject,

    // The deployment turns off every machine credential kind for it.
    NotOffered,
}

// Whether a project can limit its secrets to these machines now, and why not.
public record class SecretDeliveryOption
{
    public required SecretDeliveryKind Kind { get; init; }

    public required SecretDeliveryAvailability Availability { get; init; }
}
