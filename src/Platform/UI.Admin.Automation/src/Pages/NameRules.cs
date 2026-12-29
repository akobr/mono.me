using System.Text.RegularExpressions;

namespace _42.Platform.UI.Admin.Automation.Pages;

// The client's checks of an organization, project or view name (app/forms/names.schema.ts, which mirrors the API's
// NameRules): New organization, New project and New view take their messages from the same schema.
public static partial class NameRules
{
    // A name against the pattern, the same for every kind of name.
    public const string PatternMessage = "Use 2 to 63 lower-case letters, digits or hyphens, starting with a letter or a digit.";

    // The names that the form of a project or a view refuses (reservedProjectAndViewNames).
    private static readonly HashSet<string> ReservedForProjectsAndViews = new(StringComparer.Ordinal)
    {
        "access",
        "audit",
        "certificates",
        "invitations",
        "key-values",
        "machines",
        "members",
        "settings",
        "usage",
        "views",
    };

    // As the form reads the name, without the spaces around it.
    public static bool MatchesPattern(string name)
    {
        return Pattern().IsMatch(name.Trim());
    }

    public static bool IsReservedForProjectsAndViews(string name)
    {
        return ReservedForProjectsAndViews.Contains(name.Trim());
    }

    [GeneratedRegex(@"^[a-z0-9][a-z0-9-]{1,62}\z")]
    private static partial Regex Pattern();
}
