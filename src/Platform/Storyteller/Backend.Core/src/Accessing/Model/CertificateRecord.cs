namespace _42.Platform.Storyteller.Accessing;

// SerialNumber, NotBefore and NotAfter are null on a machine stored before they were kept. They describe the current
// certificate and decide nothing: the validity is checked on the presented certificate itself.
public record CertificateRecord(
    string MachineAccessId,
    string Thumbprint,
    string? PreviousThumbprint,
    DateTimeOffset? PreviousValidUntil,
    string? SerialNumber,
    DateTimeOffset? NotBefore,
    DateTimeOffset? NotAfter,
    bool IsRevoked,
    IReadOnlyList<MachineScope> Scopes,
    string? AnnotationKey,
    DateTimeOffset? LastRenewalAt,
    MachineCredentialKind? CredentialKind = null);
