namespace _42.Platform.UI.Admin.AutomationTests.Checks;

// What GuideExcerpts found in the guide: the chapters it read, the excerpts it compared with their sources, every
// problem, in the order of the chapters and their lines, and every sketch (also those that are a problem).
public sealed record GuideExcerptReport(int Chapters, int Excerpts, IReadOnlyList<GuideProblem> Problems, IReadOnlyList<GuideSketch> Sketches)
{
    public static GuideExcerptReport Combine(IEnumerable<GuideExcerptReport> reports)
    {
        ArgumentNullException.ThrowIfNull(reports);

        var all = reports.ToList();
        return new GuideExcerptReport(
            all.Sum(report => report.Chapters),
            all.Sum(report => report.Excerpts),
            all.SelectMany(report => report.Problems).ToList(),
            all.SelectMany(report => report.Sketches).ToList());
    }
}
