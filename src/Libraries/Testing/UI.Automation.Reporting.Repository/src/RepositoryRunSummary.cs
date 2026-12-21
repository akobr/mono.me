using System.Globalization;
using System.Text;

namespace _42.Testing.UI.Automation.Reporting.Repository;

// The summary.md of a run in the recording store: the run (its name, id, commit, times and environment), the totals,
// a row per case of the repository that the run's tests link (by id or alias; the case named by its id, linked by
// CaseUrlTemplate) with the worst outcome of its tests (Failed, Timeout and Cancelled over Blocked over Skipped over
// Passed; Not run when none was reported), its tests and its recording sets of the run's commit, of every variant (else
// the newest set of each variant), each linked relative to the summary, runs/<run>/summary.md to <case id>/<file>; then
// how many tests link no case, and the run's warnings.
internal static class RepositoryRunSummary
{
    public const string FileName = "summary.md";

    public const string NotRun = "Not run";

    // The cases that the planned and reported tests link, in the order of their first test, and the number of tests
    // that link no case of the repository; Sets are empty (the reporter lists them from the store).
    public static (IReadOnlyList<RepositoryRunCase> Cases, int Unlinked) Collect(IReadOnlyList<TestIdentity> planned, IReadOnlyList<TestResultReport> results, RepositoryCaseCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(planned);
        ArgumentNullException.ThrowIfNull(results);
        ArgumentNullException.ThrowIfNull(catalog);

        var last = new Dictionary<string, TestResultReport>(StringComparer.Ordinal);
        foreach (var result in results)
        {
            last[result.Test.Id] = result;
        }

        var cases = new OrderedDictionary<string, (RepositoryCase Case, List<TestIdentity> Tests)>(StringComparer.OrdinalIgnoreCase);
        var unlinked = 0;
        foreach (var test in planned.Concat(results.Select(result => result.Test)).DistinctBy(test => test.Id, StringComparer.Ordinal))
        {
            var found = test.Cases
                .Where(link => link.AppliesTo(RepositoryProvider.SystemName))
                .Select(link => catalog.Find(link.Id))
                .OfType<RepositoryCase>()
                .DistinctBy(testCase => testCase.Id, StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (found.Count == 0)
            {
                unlinked++;
                continue;
            }

            foreach (var testCase in found)
            {
                if (!cases.TryGetValue(testCase.Id, out var entry))
                {
                    entry = (testCase, []);
                    cases.Add(testCase.Id, entry);
                }

                entry.Tests.Add(test);
            }
        }

        var collected = cases.Values
            .Select(entry => new RepositoryRunCase(entry.Case, entry.Tests, Worst(entry.Tests.Select(test => last.TryGetValue(test.Id, out var result) ? result.Outcome : (TestOutcome?)null)), []))
            .ToArray();
        return (collected, unlinked);
    }

    public static string Write(TestRunDescriptor run, TestRunSummary summary, string commit, IReadOnlyList<RepositoryRunCase> cases, int unlinked, RepositoryOptions options)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(summary);
        ArgumentNullException.ThrowIfNull(commit);
        ArgumentNullException.ThrowIfNull(cases);
        ArgumentNullException.ThrowIfNull(options);

        var text = new StringBuilder();
        Line(text, $"# {OneLine(run.Name)}");
        Line(text);
        Line(text, string.Create(CultureInfo.InvariantCulture, $"Run `{run.RunId}` of the commit `{commit}`, from {run.StartedAt.ToUniversalTime():yyyy-MM-dd HH:mm:ss} to {summary.FinishedAt.ToUniversalTime():yyyy-MM-dd HH:mm:ss} UTC."));
        (string Name, string Key)[] shown = [("profile", TestRunProperties.Profile), ("target", TestRunProperties.Target), ("branch", TestRunProperties.Branch)];
        var environment = shown
            .Where(item => run.Properties.TryGetValue(item.Key, out var value) && !string.IsNullOrWhiteSpace(value))
            .Select(item => $"{item.Name} `{OneLine(run.Properties[item.Key])}`")
            .ToList();
        if (run.Properties.TryGetValue(TestRunProperties.BuildUrl, out var buildUrl) && Uri.TryCreate(buildUrl, UriKind.Absolute, out _))
        {
            environment.Add($"[build {OneLine(run.Properties.GetValueOrDefault(TestRunProperties.BuildNumber) ?? "log")}]({buildUrl})");
        }

        if (environment.Count > 0)
        {
            Line(text, $"With the {string.Join(", ", environment)}.");
        }

        Line(text);
        Line(text, "| Passed | Failed | Skipped | Blocked | Total |");
        Line(text, "|---:|---:|---:|---:|---:|");
        Line(text, string.Create(CultureInfo.InvariantCulture, $"| {summary.Passed} | {summary.Failed} | {summary.Skipped} | {summary.Blocked} | {summary.Total} |"));
        Line(text);
        Line(text, "## Cases");
        Line(text);
        if (cases.Count == 0)
        {
            Line(text, "No test of the run links a case of the repository.");
        }
        else
        {
            Line(text, "| Case | Title | Outcome | Tests | Recordings |");
            Line(text, "|---|---|---|---|---|");
            foreach (var item in cases)
            {
                var url = options.FormatCaseUrl(item.Case);
                var caseCell = url is null ? Cell(item.Case.Id) : $"[{Cell(item.Case.Id)}]({url.AbsoluteUri})";
                var tests = string.Join(", ", item.Tests.Select(test => $"`{Cell(TestName(test))}`"));
                Line(text, $"| {caseCell} | {Cell(item.Case.Title)} | {item.Outcome?.ToString() ?? NotRun} | {tests} | {Recordings(item.Sets, commit)} |");
            }
        }

        if (unlinked > 0)
        {
            Line(text);
            Line(text, string.Create(CultureInfo.InvariantCulture, $"{unlinked} {(unlinked == 1 ? "test" : "tests")} of the run {(unlinked == 1 ? "links" : "link")} no case of the repository."));
        }

        if (summary.Warnings.Count > 0)
        {
            Line(text);
            Line(text, "## Warnings");
            Line(text);
            foreach (var warning in summary.Warnings)
            {
                Line(text, $"- {OneLine(warning)}");
            }
        }

        return text.ToString();
    }

    // Failed, Timeout and Cancelled over Blocked over Skipped over Passed; null when nothing was reported.
    public static TestOutcome? Worst(IEnumerable<TestOutcome?> outcomes)
    {
        ArgumentNullException.ThrowIfNull(outcomes);

        var reported = outcomes.OfType<TestOutcome>().ToArray();
        return reported.Length == 0 ? null : reported.MaxBy(Rank);
    }

    private static int Rank(TestOutcome outcome)
    {
        return outcome switch
        {
            TestOutcome.Passed => 0,
            TestOutcome.Skipped => 1,
            TestOutcome.Blocked => 2,
            _ => 3,
        };
    }

    // The sets of the commit, of every variant; else the newest set of each variant (the sets come newest first). Each is
    // linked by its video (else its timeline, else its first file), its text the day, the commit and the variant.
    private static string Recordings(IReadOnlyList<RecordingSet> sets, string commit)
    {
        var shown = sets.Where(set => string.Equals(set.Commit, commit, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (shown.Length == 0)
        {
            shown = [.. sets.DistinctBy(set => set.Variant)];
        }

        if (shown.Length == 0)
        {
            return "–";
        }

        return string.Join(", ", shown.Select(set =>
        {
            var file = set.Find(RecordingSetFiles.Video) ?? set.Find(RecordingSetFiles.Timeline) ?? set.Files[0];
            var variant = set.Variant is null ? string.Empty : $" ({set.Variant})";
            var label = string.Create(CultureInfo.InvariantCulture, $"{set.Date:yyyy-MM-dd} {set.Commit}{variant}{(set.Complete ? string.Empty : " (no video)")}");
            return $"[{Cell(label)}](../../{string.Join('/', file.Locator.Split(RecordingStorePaths.Separator).Select(Uri.EscapeDataString))})";
        }));
    }

    private static string TestName(TestIdentity test)
    {
        var className = test.ClassName[(test.ClassName.LastIndexOf('.') + 1)..];
        return $"{className}.{(string.IsNullOrEmpty(test.DisplayName) ? test.MethodName : test.DisplayName)}";
    }

    private static string Cell(string text)
    {
        return OneLine(text).Replace("|", "\\|", StringComparison.Ordinal);
    }

    private static string OneLine(string text)
    {
        return text.ReplaceLineEndings(" ").Trim();
    }

    // The summary's lines end with '\n' on every platform.
    private static void Line(StringBuilder text, string line = "")
    {
        text.Append(line).Append('\n');
    }
}
