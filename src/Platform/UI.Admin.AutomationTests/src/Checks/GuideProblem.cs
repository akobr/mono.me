namespace _42.Platform.UI.Admin.AutomationTests.Checks;

// A problem of the guide's examples (GuideExcerpts) or links (GuideLinks): Chapter is the chapter's path from the
// repository, with '/', and Line the line of the marker, the fence or the link in it (0 for a problem of the guide's
// folder).
public sealed record GuideProblem(string Chapter, int Line, string Message)
{
    public override string ToString()
    {
        return Line > 0 ? $"{Chapter}:{Line}: {Message}" : $"{Chapter}: {Message}";
    }
}
