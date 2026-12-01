using _42.Platform.Storyteller.Api.Agreements;

namespace _42.Platform.Storyteller.Api.Functions.UnitTests;

// The Legal settings of the handler tests. The two versions differ, so a test tells one document from the other, and
// neither is a word of the messages.
internal static class AgreementsSettings
{
    public const string CustomerLicenseVersion = "0.3";
    public const string CustomerLicenseUrl = "https://42for.software/legal/customer-license-agreement";
    public const string DataProcessingVersion = "0.2";
    public const string DataProcessingUrl = "https://42for.software/legal/data-processing-agreement";

    public static AgreementsOptions Options(string? customerLicenseEffectiveFrom = null, string? dataProcessingEffectiveFrom = null)
    {
        return new AgreementsOptions
        {
            CustomerLicenseVersion = CustomerLicenseVersion,
            CustomerLicenseUrl = CustomerLicenseUrl,
            CustomerLicenseEffectiveFrom = customerLicenseEffectiveFrom,
            DataProcessingVersion = DataProcessingVersion,
            DataProcessingUrl = DataProcessingUrl,
            DataProcessingEffectiveFrom = dataProcessingEffectiveFrom,
        };
    }

    // The settings as the handlers read them, per request; CurrentValue can change between two requests.
    public static SettableOptionsMonitor<AgreementsOptions> Monitor(AgreementsOptions? options = null)
    {
        return new SettableOptionsMonitor<AgreementsOptions>(options ?? Options());
    }

    // The current versions as a client sends them.
    public static string CurrentVersionsBody()
    {
        return FunctionTestDoubles.ToJsonBody(new V1.Models.AgreementVersions { CustomerLicenseVersion = CustomerLicenseVersion, DataProcessingVersion = DataProcessingVersion });
    }
}
