namespace _42.Platform.Storyteller.Accessing.Model;

// An acceptance of the agreements to record. The service trusts the versions: the API checks them against its settings
// before it calls it.
public record class AgreementAcceptanceCreate
{
    public required string CustomerLicenseVersion { get; init; }

    public required string DataProcessingVersion { get; init; }

    // Organization, Exhibition or SignIn (AgreementAcceptancePaths).
    public required string Path { get; init; }

    // The configured dates the versions apply from, kept with the notices to the Owners; the acceptance doesn't store them.
    public DateOnly? CustomerLicenseEffectiveFrom { get; init; }

    public DateOnly? DataProcessingEffectiveFrom { get; init; }
}
