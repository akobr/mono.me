namespace _42.Platform.Storyteller.Accessing.Model;

// An acceptance of the agreements to record. The service trusts the versions: the API checks them against its settings
// before it calls it.
public record class AgreementAcceptanceCreate
{
    public required string CustomerLicenseVersion { get; init; }

    // Null for a private person (SignedUpAs Consumer), who doesn't accept the Data Processing Agreement.
    public string? DataProcessingVersion { get; init; }

    // Organization, Exhibition, SignIn or SwitchToBusiness (AgreementAcceptancePaths).
    public required string Path { get; init; }

    // Business or Consumer (AgreementSignUps). The service refuses Consumer for an account whose latest acceptance is
    // Business, or that has none.
    public required string SignedUpAs { get; init; }

    // True when the sign-up asked whether the person is at least 18; null where it wasn't asked.
    public bool? AgeConfirmed { get; init; }

    // The configured dates the versions apply from, kept with the notices to the Owners; the acceptance doesn't store them.
    public DateOnly? CustomerLicenseEffectiveFrom { get; init; }

    public DateOnly? DataProcessingEffectiveFrom { get; init; }
}
