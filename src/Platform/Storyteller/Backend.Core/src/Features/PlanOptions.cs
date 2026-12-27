using System.Globalization;

namespace _42.Platform.Storyteller.Features;

// The plans of the organizations (section Plans of the app settings). Off by default: every organization then has every
// feature that the deployment offers. Read at the start only, never from the platform, because a writer of the platform's
// own configuration could otherwise lift every limit.
public sealed class PlanOptions
{
    public const string SectionName = "Plans";

    public const int MaxGraceDays = 3650;

    public bool Enabled { get; set; }

    // From when on the plans decide. What an organization had before counts as ended at that moment, so its machines go on
    // for GraceDays after it. ISO 8601 with a time zone; a text, because a date without one would follow the time zone of
    // the host.
    public string? IntroducedAt { get; set; }

    // Where the definitions (rst.storyteller) and the plans of the organizations (usg.{organization}.storyteller) are.
    // Its organization is the operator's: it has every feature that the deployment offers.
    public string Project { get; set; } = "42dotnet.main";

    public string View { get; set; } = Constants.DefaultViewName;

    // How long the machines of a kind go on working after the plan of their organization stopped including it.
    public int GraceDays { get; set; } = 60;

    // Null when the settings can be used, else why not.
    public static string? Validate(PlanOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (options.GraceDays is < 0 or > MaxGraceDays)
        {
            return $"{SectionName}:{nameof(GraceDays)} must be between 0 and {MaxGraceDays}.";
        }

        if (!options.Enabled)
        {
            return null;
        }

        if (!options.TryGetIntroducedAt(out _))
        {
            return $"{SectionName}:{nameof(IntroducedAt)} must be a date and time with a time zone, such as 2027-02-01T00:00:00Z, while {SectionName}:{nameof(Enabled)} is true.";
        }

        if (!options.TryGetProject(out _, out _))
        {
            return $"{SectionName}:{nameof(Project)} must name a project as organization.project.";
        }

        return NameRules.IsValidName(options.View)
            ? null
            : $"{SectionName}:{nameof(View)} must name a view.";
    }

    public bool TryGetIntroducedAt(out DateTimeOffset introducedAt)
    {
        introducedAt = default;

        // "K" of the round-trip kind: a text without a time zone parses as Unspecified and is refused.
        return DateTime.TryParse(IntroducedAt, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed)
            && parsed.Kind != DateTimeKind.Unspecified
            && DateTimeOffset.TryParse(IntroducedAt, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out introducedAt);
    }

    public bool TryGetProject(out string organization, out string project)
    {
        var parts = (Project ?? string.Empty).Split('.');
        organization = parts[0];
        project = parts.Length > 1 ? parts[1] : string.Empty;
        return parts.Length == 2 && parts.All(NameRules.IsValidName);
    }
}
