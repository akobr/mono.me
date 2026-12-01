using _42.Platform.Storyteller.Accessing.Model;

namespace _42.Platform.Storyteller.Api.Agreements;

// The check of the versions a client showed: only the current ones are recorded. Missing versions are outdated versions,
// so an older client is refused with a message that names the current ones, not let through without a record.
internal static class AgreementVersionsCheck
{
    // The acceptance to record when both versions are the current ones; 409 AgreementVersionsOutdated otherwise. Only for a
    // deployment that asks for the agreements.
    public static AgreementAcceptanceCreate Accept(AgreementsOptions options, string? customerLicenseVersion, string? dataProcessingVersion, string path)
    {
        if (!options.Matches(customerLicenseVersion, dataProcessingVersion))
        {
            throw Outdated(options);
        }

        return new AgreementAcceptanceCreate
        {
            CustomerLicenseVersion = options.CustomerLicenseVersion!,
            DataProcessingVersion = options.DataProcessingVersion!,
            Path = path,
            CustomerLicenseEffectiveFrom = options.CustomerLicenseEffectiveFromDate,
            DataProcessingEffectiveFrom = options.DataProcessingEffectiveFromDate,
        };
    }

    // Its own code, not Conflict: the join never tries it again, and the clients tell it from an existing organization.
    // The message names the current versions, so an older client prints something useful.
    public static ConflictException Outdated(AgreementsOptions options)
    {
        return new ConflictException(
            $"The agreements changed, or the request did not name them. The current ones are the Customer License Agreement {options.CustomerLicenseVersion} and the Data Processing Agreement {options.DataProcessingVersion}: review them (GET v1/access/agreements) and send their versions.",
            ErrorCodes.AgreementVersionsOutdated);
    }
}
