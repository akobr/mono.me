using System.Globalization;
using System.Text.RegularExpressions;

namespace _42.Platform.Storyteller.Api.Agreements;

// The current versions of the Customer License Agreement and the Data Processing Agreement, and where the clients link
// them and the privacy policy (section Legal). The two versions and the two URLs are set together, or none is: without
// them the deployment asks for no agreements, and nothing is checked, recorded or asked (a self-hosted deployment has
// terms of its own).
public partial class AgreementsOptions
{
    public const string SectionName = "Legal";

    // The format of an effective date.
    public const string DateFormat = "yyyy-MM-dd";

    // The current version of the CLA, e.g. 0.1.
    public string? CustomerLicenseVersion { get; set; }

    // Where the clients link the CLA.
    public string? CustomerLicenseUrl { get; set; }

    // Optional, yyyy-MM-dd: from when this version of the CLA applies; kept with the notices to the Owners.
    public string? CustomerLicenseEffectiveFrom { get; set; }

    // The same for the DPA.
    public string? DataProcessingVersion { get; set; }

    public string? DataProcessingUrl { get; set; }

    public string? DataProcessingEffectiveFrom { get; set; }

    // Optional, only with the four: where the clients link the privacy policy for a private person, who accepts no DPA.
    // Linked, not accepted, so it has no version.
    public string? PrivacyPolicyUrl { get; set; }

    // All four are set: the deployment asks for the agreements.
    public bool IsConfigured => !string.IsNullOrWhiteSpace(CustomerLicenseVersion)
        && !string.IsNullOrWhiteSpace(CustomerLicenseUrl)
        && !string.IsNullOrWhiteSpace(DataProcessingVersion)
        && !string.IsNullOrWhiteSpace(DataProcessingUrl);

    // None is set, or all four are, in their formats, with an effective date and the privacy policy only in their
    // formats. A date or a privacy policy alone asks for nothing, so it is a mistake too. Everything is compared as
    // written, so no value may have white space around it.
    public bool IsValid => IsConfigured
        ? IsValidVersion(CustomerLicenseVersion)
            && IsValidVersion(DataProcessingVersion)
            && IsValidUrl(CustomerLicenseUrl)
            && IsValidUrl(DataProcessingUrl)
            && IsValidOptionalDate(CustomerLicenseEffectiveFrom)
            && IsValidOptionalDate(DataProcessingEffectiveFrom)
            && IsValidOptionalUrl(PrivacyPolicyUrl)
        : string.IsNullOrWhiteSpace(CustomerLicenseVersion)
            && string.IsNullOrWhiteSpace(CustomerLicenseUrl)
            && string.IsNullOrWhiteSpace(DataProcessingVersion)
            && string.IsNullOrWhiteSpace(DataProcessingUrl)
            && string.IsNullOrWhiteSpace(CustomerLicenseEffectiveFrom)
            && string.IsNullOrWhiteSpace(DataProcessingEffectiveFrom)
            && string.IsNullOrWhiteSpace(PrivacyPolicyUrl);

    // The parsed dates; null when not set (or not valid, which stops the start).
    public DateOnly? CustomerLicenseEffectiveFromDate => ParseDate(CustomerLicenseEffectiveFrom);

    public DateOnly? DataProcessingEffectiveFromDate => ParseDate(DataProcessingEffectiveFrom);

    // Both versions are the current ones. Compared as written: there is no order of versions, anything else is outdated.
    public bool Matches(string? customerLicenseVersion, string? dataProcessingVersion)
    {
        return MatchesCustomerLicense(customerLicenseVersion)
            && string.Equals(dataProcessingVersion, DataProcessingVersion, StringComparison.Ordinal);
    }

    // The version of the CLA is the current one: all a private person accepts.
    public bool MatchesCustomerLicense(string? customerLicenseVersion)
    {
        return IsConfigured
            && string.Equals(customerLicenseVersion, CustomerLicenseVersion, StringComparison.Ordinal);
    }

    // 1 to 32 letters, digits, dots, underscores or hyphens, starting with a letter or a digit. \z, not $, which would
    // also take a version with a newline after it.
    [GeneratedRegex(@"^[0-9A-Za-z][0-9A-Za-z._-]{0,31}\z", RegexOptions.CultureInvariant)]
    private static partial Regex VersionPattern();

    private static bool IsValidVersion(string? version)
    {
        return version is not null && VersionPattern().IsMatch(version);
    }

    // An absolute https URL; http only on localhost, for a local document.
    private static bool IsValidUrl(string? url)
    {
        if (url is null || url.Trim().Length != url.Length || !Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return false;
        }

        return uri.Scheme == Uri.UriSchemeHttps
            || (uri.Scheme == Uri.UriSchemeHttp && string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsValidOptionalUrl(string? url)
    {
        return string.IsNullOrWhiteSpace(url) || IsValidUrl(url);
    }

    private static bool IsValidOptionalDate(string? date)
    {
        return string.IsNullOrWhiteSpace(date) || ParseDate(date) is not null;
    }

    private static DateOnly? ParseDate(string? date)
    {
        return DateOnly.TryParseExact(date, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
            ? parsed
            : null;
    }
}
