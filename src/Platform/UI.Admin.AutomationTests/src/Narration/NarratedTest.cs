namespace _42.Platform.UI.Admin.AutomationTests.Narration;

// A test of Tests/ as TestNarration read it: its file (below Tests/) and line, area, class, method, case ids and steps;
// the hash of its source's tokens, whether it runs on the phone layout only, and the identifiers it uses (to find the
// tests of a changed page object).
public sealed record NarratedTest(string File, int Line, string Area, string Class, string Method, IReadOnlyList<string> Cases, IReadOnlyList<NarratedStep> Steps)
{
    public string Name => $"{Class}.{Method}";

    public bool IsNarrated => Steps.Count > 0;

    public string SourceHash { get; init; } = string.Empty;

    public bool Phone { get; init; }

    public IReadOnlySet<string> Identifiers { get; init; } = new HashSet<string>(StringComparer.Ordinal);

    // The [TestCase] links of the test without an id ([TestCase("")]): not in Cases, reported by the check.
    public int BlankCases { get; init; }
}
