namespace _42.Platform.Cli.AutomationTests.Tests.Account;

// What sform prints around the deletion of an organization or a project (AccessPointDeleteCommand, …DeletedCommand,
// DeletionConsoleExtensions): the preview's counts, and under "# Deleted organizations and projects" a row per open
// deletion (Key, Kind, Deleted, By, Status, Purged after, Restorable; SformResult.TableRow reads it), or "Nothing is
// deleted.".
internal static class DeletionOutput
{
    public const string DeletedHeader = "# Deleted organizations and projects";

    // The labels of the counts of an organization's or a project's preview, in the order sform prints them.
    public static readonly IReadOnlyList<string> PointCounts = ["Views", "Annotations", "Configurations", "Public pairs", "Secrets", "Machines", "Members", "Pending invitations"];

    // The row of account points deleted: of the kind (organization or project), pending, and restorable (its last cell).
    public static bool IsPendingAndRestorable(IReadOnlyList<string>? row, string kind)
    {
        return row is not null
            && row.Contains(kind, StringComparer.Ordinal)
            && row.Contains("pending", StringComparer.Ordinal)
            && row[^1] == "yes";
    }
}
