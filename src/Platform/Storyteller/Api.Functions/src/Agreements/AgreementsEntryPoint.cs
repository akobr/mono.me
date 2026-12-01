using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace _42.Platform.Storyteller.Api.Agreements;

public static class AgreementsEntryPoint
{
    private const string CustomerLicenseVersion = $"{AgreementsOptions.SectionName}:{nameof(AgreementsOptions.CustomerLicenseVersion)}";
    private const string CustomerLicenseUrl = $"{AgreementsOptions.SectionName}:{nameof(AgreementsOptions.CustomerLicenseUrl)}";
    private const string CustomerLicenseEffectiveFrom = $"{AgreementsOptions.SectionName}:{nameof(AgreementsOptions.CustomerLicenseEffectiveFrom)}";
    private const string DataProcessingVersion = $"{AgreementsOptions.SectionName}:{nameof(AgreementsOptions.DataProcessingVersion)}";
    private const string DataProcessingUrl = $"{AgreementsOptions.SectionName}:{nameof(AgreementsOptions.DataProcessingUrl)}";
    private const string DataProcessingEffectiveFrom = $"{AgreementsOptions.SectionName}:{nameof(AgreementsOptions.DataProcessingEffectiveFrom)}";
    private const string PrivacyPolicyUrl = $"{AgreementsOptions.SectionName}:{nameof(AgreementsOptions.PrivacyPolicyUrl)}";

    // One to three of the four Legal settings, an effective date or the privacy policy without them, or a value out of
    // its format stops the start; the message names the settings, never their values.
    public static IServiceCollection AddAgreements(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<AgreementsOptions>()
            .Bind(configuration.GetSection(AgreementsOptions.SectionName))
            .Validate(
                options => options.IsValid,
                $"{CustomerLicenseVersion}, {CustomerLicenseUrl}, {DataProcessingVersion} and {DataProcessingUrl} must be set together or not at all, and {CustomerLicenseEffectiveFrom}, {DataProcessingEffectiveFrom} and {PrivacyPolicyUrl} only with them; a version is 1 to 32 letters, digits, dots, underscores or hyphens, starting with a letter or a digit; a URL is an absolute https URL (http only on localhost); a date is {AgreementsOptions.DateFormat}; no value may have surrounding white space.")
            .ValidateOnStart();
        return services;
    }
}
