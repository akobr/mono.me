using _42.Platform.Storyteller.Api.Agreements;
using _42.Platform.Storyteller.Api.V1.Models;

namespace _42.Platform.Storyteller.Api.Functions.UnitTests;

// The Legal settings of the handler tests. The two versions differ, so a test tells one document from the other, and
// neither is a word of the messages.
internal static class AgreementsSettings
{
    public const string CustomerLicenseVersion = "0.3";
    public const string CustomerLicenseUrl = "https://42for.software/legal/customer-license-agreement";
    public const string DataProcessingVersion = "0.2";
    public const string DataProcessingUrl = "https://42for.software/legal/data-processing-agreement";
    public const string PrivacyPolicyUrl = "https://42for.software/legal/privacy-policy";

    public const string SignUpIncompleteMessage = "Say whether the account signs up as a business or as a private person (SignedUpAs: Business or Consumer), and confirm that the person is at least 18 (AgeConfirmed: true).";
    public const string OutdatedMessage = "The agreements changed, or the request did not name them. The current ones are the Customer License Agreement 0.3 and the Data Processing Agreement 0.2: review them (GET v1/access/agreements) and send their versions.";
    public const string ConsumerOutdatedMessage = "The agreements changed, or the request did not name them. The current one for a private person is the Customer License Agreement 0.3: review it (GET v1/access/agreements) and send its version.";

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
            PrivacyPolicyUrl = PrivacyPolicyUrl,
        };
    }

    // The settings as the handlers read them, per request; CurrentValue can change between two requests.
    public static SettableOptionsMonitor<AgreementsOptions> Monitor(AgreementsOptions? options = null)
    {
        return new SettableOptionsMonitor<AgreementsOptions>(options ?? Options());
    }

    // The current versions as a client sends them to accept, without a capacity: the account's own.
    public static string CurrentVersionsBody()
    {
        return FunctionTestDoubles.ToJsonBody(new AgreementAcceptanceRequest { CustomerLicenseVersion = CustomerLicenseVersion, DataProcessingVersion = DataProcessingVersion });
    }

    // A sign-up with the current versions: both for a business, the CLA for a private person, and the age confirmed.
    public static string SignUpBody(string signedUpAs = AgreementSignUps.Business)
    {
        return FunctionTestDoubles.ToJsonBody(new AgreementAcceptanceRequest
        {
            CustomerLicenseVersion = CustomerLicenseVersion,
            DataProcessingVersion = signedUpAs == AgreementSignUps.Consumer ? null : DataProcessingVersion,
            SignedUpAs = signedUpAs,
            AgeConfirmed = true,
        });
    }
}
