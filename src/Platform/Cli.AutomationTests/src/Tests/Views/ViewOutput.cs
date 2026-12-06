using _42.Platform.Cli.AutomationTests.Running;

namespace _42.Platform.Cli.AutomationTests.Tests.Views;

// What sform story views prints (ViewListCommand, ViewDeleteCommand): under "# Views of <org>.<project>" a row per view
// (Name, Default, Registered, Created, [Deleted, Purged after,] Description; SformResult.TableRow reads it), and the
// counts of a view's delete preview.
internal static class ViewOutput
{
    // The labels of the counts of a view's preview, in the order sform prints them.
    public static readonly IReadOnlyList<string> PreviewCounts = ["Annotations", "Configurations", "Public pairs", "Secrets"];

    // "# Views of <org>.<project>", the header of the list.
    public static string ListHeader(string projectKey)
    {
        return $"# Views of {projectKey}";
    }

    // The line of the view's row as printed (its cells separated by spaces), or null when the list has no row of it.
    public static string? RowLineOf(SformResult result, string view)
    {
        ArgumentNullException.ThrowIfNull(result);
        return result.TableRow(view) is { } row ? string.Join(' ', row) : null;
    }

    // The arguments of a view command with the project of -p and no -v: create, delete and restore take the view as their
    // argument and refuse a -v that names another one, and list does not use -v.
    public static string[] Command(string projectKey, params string[] arguments)
    {
        return ["story", "views", .. arguments, "-p", projectKey];
    }
}
