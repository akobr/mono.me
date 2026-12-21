using System.Text.Json;
using _42.Testing.UI.Automation.Reporting.Repository.UnitTests.Fakes;

namespace _42.Testing.UI.Automation.Reporting.Repository.UnitTests;

public sealed class RepositoryRunReporterTests
{
    private const string Folder = "runs/20261219-091500-3a6b6db";

    private static readonly DateTimeOffset StartedAt = new(2026, 12, 19, 10, 15, 0, TimeSpan.FromHours(1));

    private static readonly TestRunDescriptor Run = new(
        "20261219-101500-abcd",
        "CLI automation tests",
        null,
        StartedAt,
        new Dictionary<string, string> { [TestRunProperties.Profile] = "recording", [TestRunProperties.Branch] = "feat/424-432" });

    private static readonly TestIdentity Restore = Test("Schema_Restore(type)", new TestCaseLink("491", null));

    private static readonly TestIdentity List = Test("Schema_List", new TestCaseLink("SCH-LST-01", null));

    private static readonly TestIdentity Unlinked = Test("Schema_Other", new TestCaseLink("999", null));

    private readonly MemoryRecordingStore store = new();

    private readonly RepositoryCaseCatalog cases = RepositoryCases.Load(CaseFiles.Root, CaseFiles.Folder(
        (CaseFiles.ExamplePath, CaseFiles.Example),
        ("Schemas/SchemaListTests/SCH-LST-01.md", CaseFiles.Case("SCH-LST-01", "SchemaListTests.Schema_List"))));

    [Fact]
    public async Task Complete_WritesTheResultsAndTheSummaryOfTheRun_IntoTheStore()
    {
        store.Add("SCH-TYP-06/case-SCH-TYP-06-20261219-3a6b6db.timeline.json", "{}");
        store.Add("SCH-TYP-06/case-SCH-TYP-06-20261219-3a6b6db.webm", "video");
        store.Add("SCH-LST-01/case-SCH-LST-01-20261201-1111111.webm", "video");
        var reporter = Create(new RepositoryOptions { Runs = true, CaseUrlTemplate = "https://example.com/cases/{Path}" });

        await reporter.StartAsync(Run, [Restore, List, Unlinked], TestContext.Current.CancellationToken);
        await reporter.ReportAsync([Result(Restore, TestOutcome.Failed), Result(List, TestOutcome.Skipped)], TestContext.Current.CancellationToken);
        await reporter.ReportAsync([Result(Restore, TestOutcome.Passed)], TestContext.Current.CancellationToken);
        await reporter.CompleteAsync(new TestRunSummary(StartedAt.AddMinutes(5), 1, 0, 1, 0, ["A warning\nof two lines."]), TestContext.Current.CancellationToken);

        reporter.RunFolder.ShouldBe(Folder);
        store.Puts.ShouldBe([$"{Folder}/results.jsonl", $"{Folder}/summary.md"]);
        store.Text($"{Folder}/summary.md").ShouldBe(
            "# CLI automation tests\n" +
            "\n" +
            "Run `20261219-101500-abcd` of the commit `3a6b6db`, from 2026-12-19 09:15:00 to 2026-12-19 09:20:00 UTC.\n" +
            "With the profile `recording`, branch `feat/424-432`.\n" +
            "\n" +
            "| Passed | Failed | Skipped | Blocked | Total |\n" +
            "|---:|---:|---:|---:|---:|\n" +
            "| 1 | 0 | 1 | 0 | 2 |\n" +
            "\n" +
            "## Cases\n" +
            "\n" +
            "| Case | Title | Outcome | Tests | Recordings |\n" +
            "|---|---|---|---|---|\n" +
            "| [SCH-TYP-06](https://example.com/cases/Schemas/SchemaRestoreTests/SCH-TYP-06.md) | `schema type restore --version` stores an earlier version; configurations that break it need `-f` | Passed | `SchemaRestoreTests.Schema_Restore(type)` | [2026-12-19 3a6b6db](../../SCH-TYP-06/case-SCH-TYP-06-20261219-3a6b6db.webm) |\n" +
            "| [SCH-LST-01](https://example.com/cases/Schemas/SchemaListTests/SCH-LST-01.md) | The case SCH-LST-01 | Skipped | `SchemaRestoreTests.Schema_List` | [2026-12-01 1111111](../../SCH-LST-01/case-SCH-LST-01-20261201-1111111.webm) |\n" +
            "\n" +
            "1 test of the run links no case of the repository.\n" +
            "\n" +
            "## Warnings\n" +
            "\n" +
            "- A warning of two lines.\n");
    }

    // The list of the first case ends after that of the second began: lists one after another would wait for ever.
    [Fact]
    public async Task Complete_ListsTheRecordingsOfItsCases_AtTheSameTime_AndKeepsTheirOrder()
    {
        store.Add("SCH-TYP-06/case-SCH-TYP-06-20261219-3a6b6db.webm", "video");
        store.Add("SCH-LST-01/case-SCH-LST-01-20261201-1111111.webm", "video");
        var second = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        store.Listing = async prefix =>
        {
            if (prefix.StartsWith("SCH-LST-01/", StringComparison.Ordinal))
            {
                second.SetResult();
            }
            else if (prefix.StartsWith("SCH-TYP-06/", StringComparison.Ordinal))
            {
                await second.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
            }
        };
        var reporter = Create(new RepositoryOptions { Runs = true });

        await reporter.StartAsync(Run, [Restore, List], TestContext.Current.CancellationToken);
        await reporter.CompleteAsync(new TestRunSummary(StartedAt, 0, 0, 0, 0, []), TestContext.Current.CancellationToken);

        var rows = store.Text($"{Folder}/summary.md").Split('\n').Where(line => line.StartsWith("| SCH-", StringComparison.Ordinal)).ToArray();
        rows.Length.ShouldBe(2);
        rows[0].ShouldEndWith("| [2026-12-19 3a6b6db](../../SCH-TYP-06/case-SCH-TYP-06-20261219-3a6b6db.webm) |");
        rows[1].ShouldEndWith("| [2026-12-01 1111111](../../SCH-LST-01/case-SCH-LST-01-20261201-1111111.webm) |");
    }

    // SCH-TYP-06 has sets of the run's commit, one per variant, and an older one; SCH-LST-01 has none of the commit, so
    // its row shows the newest set of each variant, the set without a variant among them.
    [Fact]
    public async Task Complete_ShowsTheSetsOfTheCommit_OfEveryVariant_ElseTheNewestOfEachVariant()
    {
        var modified = new DateTimeOffset(2026, 12, 19, 12, 0, 0, TimeSpan.Zero);
        store.Add("SCH-TYP-06/case-SCH-TYP-06-20261218-1111111-type.webm", "video", modified.AddDays(-1));
        store.Add("SCH-TYP-06/case-SCH-TYP-06-20261219-3a6b6db-annotation.webm", "video", modified);
        store.Add("SCH-TYP-06/case-SCH-TYP-06-20261219-3a6b6db-type.timeline.json", "{}", modified.AddMinutes(1));
        store.Add("SCH-LST-01/case-SCH-LST-01-20261201-1111111-type.webm", "video", modified.AddDays(-18));
        store.Add("SCH-LST-01/case-SCH-LST-01-20261205-2222222-type.webm", "video", modified.AddDays(-14));
        store.Add("SCH-LST-01/case-SCH-LST-01-20261203-3333333.webm", "video", modified.AddDays(-16));
        store.Add("SCH-LST-01/case-SCH-LST-01-20261202-4444444-annotation.webm", "video", modified.AddDays(-17));
        var reporter = Create(new RepositoryOptions { Runs = true });

        await reporter.StartAsync(Run, [Restore, List], TestContext.Current.CancellationToken);
        await reporter.CompleteAsync(new TestRunSummary(StartedAt, 0, 0, 0, 0, []), TestContext.Current.CancellationToken);

        var rows = store.Text($"{Folder}/summary.md").Split('\n').Where(line => line.StartsWith("| SCH-", StringComparison.Ordinal)).ToArray();
        rows.Length.ShouldBe(2);
        rows[0].ShouldEndWith(
            "| [2026-12-19 3a6b6db (type) (no video)](../../SCH-TYP-06/case-SCH-TYP-06-20261219-3a6b6db-type.timeline.json)" +
            ", [2026-12-19 3a6b6db (annotation)](../../SCH-TYP-06/case-SCH-TYP-06-20261219-3a6b6db-annotation.webm) |");
        rows[1].ShouldEndWith(
            "| [2026-12-05 2222222 (type)](../../SCH-LST-01/case-SCH-LST-01-20261205-2222222-type.webm)" +
            ", [2026-12-03 3333333](../../SCH-LST-01/case-SCH-LST-01-20261203-3333333.webm)" +
            ", [2026-12-02 4444444 (annotation)](../../SCH-LST-01/case-SCH-LST-01-20261202-4444444-annotation.webm) |");
    }

    [Fact]
    public async Task Complete_NamesTheCasesByTheirIds_InTheResultsFile()
    {
        var reporter = Create(new RepositoryOptions { Runs = true });

        await reporter.StartAsync(Run, [Restore, Unlinked], TestContext.Current.CancellationToken);
        await reporter.ReportAsync([Result(Restore, TestOutcome.Passed)], TestContext.Current.CancellationToken);
        await reporter.CompleteAsync(new TestRunSummary(StartedAt.AddMinutes(1), 1, 0, 0, 0, []), TestContext.Current.CancellationToken);

        var lines = store.Text($"{Folder}/results.jsonl").Split('\n', StringSplitOptions.RemoveEmptyEntries);
        lines.Length.ShouldBe(2);
        using var run = JsonDocument.Parse(lines[0]);
        run.RootElement.GetProperty("kind").GetString().ShouldBe("run");
        run.RootElement.GetProperty("run").GetProperty("runId").GetString().ShouldBe(Run.RunId);
        var planned = run.RootElement.GetProperty("plannedTests");
        planned[0].GetProperty("cases")[0].GetProperty("id").GetString().ShouldBe("SCH-TYP-06");
        planned[1].GetProperty("cases")[0].GetProperty("id").GetString().ShouldBe("999");
        using var result = JsonDocument.Parse(lines[1]);
        result.RootElement.GetProperty("kind").GetString().ShouldBe("result");
        result.RootElement.GetProperty("result").GetProperty("outcome").GetString().ShouldBe("Passed");
        result.RootElement.GetProperty("result").GetProperty("test").GetProperty("cases")[0].GetProperty("id").GetString().ShouldBe("SCH-TYP-06");
    }

    [Fact]
    public async Task Complete_OfASecondRunOfTheSameSecondAndCommit_TakesTheNextFolder()
    {
        store.Add($"{Folder}/results.jsonl", "{}");
        var reporter = Create(new RepositoryOptions { Runs = true });

        await reporter.StartAsync(Run, [], TestContext.Current.CancellationToken);
        await reporter.CompleteAsync(new TestRunSummary(StartedAt, 0, 0, 0, 0, []), TestContext.Current.CancellationToken);

        reporter.RunFolder.ShouldBe($"{Folder}-2");
        store.Text($"{Folder}-2/summary.md").ShouldContain("No test of the run links a case of the repository.");
    }

    [Fact]
    public async Task Complete_WithoutAStore_WritesNothing()
    {
        var reporter = new RepositoryRunReporter(null, () => cases, new RepositoryOptions(), "3a6b6db");

        await reporter.StartAsync(Run, [Restore], TestContext.Current.CancellationToken);
        await reporter.CompleteAsync(new TestRunSummary(StartedAt, 0, 0, 0, 0, []), TestContext.Current.CancellationToken);

        reporter.RunFolder.ShouldBeNull();
        reporter.RunUrl.ShouldBeNull();
        store.Puts.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("3a6b6db0123456789", "3a6b6db")]
    [InlineData("a/b.c-d", "abcd")]
    [InlineData("  ", "local")]
    [InlineData(null, "local")]
    public void ShortCommit_KeepsWhatAStoreNameCanHold(string? commit, string expected)
    {
        RepositoryRunReporter.ShortCommit(commit).ShouldBe(expected);
    }

    [Fact]
    public void Worst_OrdersFailuresOverBlockedOverSkippedOverPassed()
    {
        RepositoryRunSummary.Worst([TestOutcome.Passed, TestOutcome.Skipped]).ShouldBe(TestOutcome.Skipped);
        RepositoryRunSummary.Worst([TestOutcome.Blocked, TestOutcome.Timeout, TestOutcome.Passed]).ShouldBe(TestOutcome.Timeout);
        RepositoryRunSummary.Worst([TestOutcome.Skipped, null, TestOutcome.Blocked]).ShouldBe(TestOutcome.Blocked);
        RepositoryRunSummary.Worst([null]).ShouldBeNull();
    }

    private static TestIdentity Test(string displayName, params TestCaseLink[] links)
    {
        var method = displayName.Split('(')[0];
        return new TestIdentity($"Suite/SchemaRestoreTests/{displayName}", displayName, "Suite.Tests.Schemas.SchemaRestoreTests", method, "Suite", [], links);
    }

    private static TestResultReport Result(TestIdentity test, TestOutcome outcome)
    {
        return new TestResultReport(test, outcome, StartedAt, TimeSpan.FromSeconds(3), 1, null, null, [], new Dictionary<string, string>());
    }

    private RepositoryRunReporter Create(RepositoryOptions options)
    {
        return new RepositoryRunReporter(store, () => cases, options, "3a6b6db0123456789", new ListLogger());
    }
}
