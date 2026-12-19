namespace _42.Platform.UI.Admin.AutomationTests.Checks;

// What GuideLinks found in the guide: the chapters it read, the relative links it resolved, and every problem, in the
// order of the chapters and their lines.
public sealed record GuideLinkReport(int Chapters, int Links, IReadOnlyList<GuideProblem> Problems)
{
    public static GuideLinkReport Combine(IEnumerable<GuideLinkReport> reports)
    {
        ArgumentNullException.ThrowIfNull(reports);

        var all = reports.ToList();
        return new GuideLinkReport(
            all.Sum(report => report.Chapters),
            all.Sum(report => report.Links),
            all.SelectMany(report => report.Problems).ToList());
    }
}
