using System.Text.RegularExpressions;

namespace _42.Platform.Exhibition.Apps.Shared;

// The settings that every application has, read from the same places of a resolved document. They are the first
// members of a tenant's settings; the application's own follow.
public sealed partial record CommonSettings(
    ApplicationSettings Application,
    BrandingSettings Branding,
    SupportSettings Support,
    IReadOnlyList<string> Features)
{
    // defaultBrandColor: the application's own color, for a document without one or with something that is no color.
    public static CommonSettings Read(ConfigurationReader configuration, string defaultBrandColor)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        return new CommonSettings(
            new ApplicationSettings(
                configuration.String("application.name"),
                configuration.String("application.version"),
                configuration.String("application.url"),
                configuration.String("application.workspace"),
                configuration.String("application.licenseServer")),
            new BrandingSettings(
                ReadColor(configuration.String("branding.primaryColor")) ?? defaultBrandColor,
                configuration.String("branding.tagline")),
            new SupportSettings(
                configuration.String("solution.supportTier"),
                configuration.Int("solution.sla.responseMinutes")),
            configuration.Strings("features", []));
    }

    // A color is #RRGGBB and nothing else: the SPA sets it as a fill, so no other text may get there.
    public static bool IsColor(string? text)
    {
        return text is not null && Color().IsMatch(text);
    }

    private static string? ReadColor(string? text)
    {
        return IsColor(text) ? text : null;
    }

    // \z and not $: a dollar also matches before a line end at the end of the text.
    [GeneratedRegex(@"^#[0-9A-Fa-f]{6}\z", RegexOptions.CultureInvariant)]
    private static partial Regex Color();
}
