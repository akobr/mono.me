using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;
using _42.Testing.UI.Automation;
using _42.Testing.UI.Automation.Reporting.Testiny;
using _42.Testing.UI.Automation.Runtime.TUnit;

namespace _42.Platform.UI.Admin.AutomationTests.Narration;

// The rules of the narration checks (NarrationChecks) on sources written here and cases in memory: a step source of
// references (a case system whose ids are not Testiny's) and the snapshot's own; no target, no Testiny service.
[Category(PlatformCategories.Narration)]
[Unreported]
public sealed class NarrationChecksTests
{
    private const string Source = """
        public sealed class SampleTests
        {
            [Test]
            [TestCase("SMP-NAR-01")]
            public async Task Narrated()
            {
                await Step(1, "Open");
                await Step("Between the steps");
                await Step(2, "Save");
            }

            [Test]
            [TestCase("SMP-NAR-02")]
            public async Task Skipping()
            {
                await Step(1, "Open");
                await Step(3, "Check");
            }

            [Test]
            [TestCase("SMP-NAR-03")]
            public async Task Unknown()
            {
                await Step(1, "Open");
            }

            [Test]
            [TestCase("SMP-NAR-01")]
            [TestCase("SMP-NAR-02")]
            public async Task Twice()
            {
                await Step(1, "Open");
            }

            [Test]
            [TestCase("SMP-NAR-04")]
            public async Task Silent() { }

            [Test]
            public async Task Unlinked() { }
        }
        """;

    [Test]
    public async Task NarratedSteps_FollowTheStepsOfTheCase_InTheStepSourceOfTheCaseSystem(CancellationToken cancellationToken)
    {
        var tests = TestNarration.Parse("Annotations/SampleTests.cs", Source, References.Instance.NormalizeCaseId);
        var checks = new NarrationChecks(new MemoryStepSource(("SMP-NAR-01", 2), ("SMP-NAR-02", 3)), "the case files", "add its file");

        var problems = await checks.NarratedStepsAsync(tests, cancellationToken);

        await Assert.That(problems).IsEquivalentTo(
        [
            "SampleTests.Skipping (Tests/Annotations/SampleTests.cs:12): the steps are 1, 3; case SMP-NAR-02 has 3 steps, so they are 1, 2, 3.",
            "SampleTests.Unknown (Tests/Annotations/SampleTests.cs:20): case SMP-NAR-03 is not in the case files; add its file.",
            "SampleTests.Twice (Tests/Annotations/SampleTests.cs:27): a narrated test links one case; it links 2.",
        ]);
    }

    [Test]
    public async Task NarratedSteps_FindTheCase_ByTheIdOfItsSystem(CancellationToken cancellationToken)
    {
        const string source = """
            public sealed class SampleTests
            {
                [Test]
                [TestCase("TC-7")]
                public async Task Narrated() { await Step(1, "Open"); }
            }
            """;
        var steps = new MemoryStepSource(("7", 1));

        var testiny = await new NarrationChecks(steps, "Testiny", "update it").NarratedStepsAsync(TestNarration.Parse("Annotations/SampleTests.cs", source, TestinyReporterProvider.Instance.NormalizeCaseId), cancellationToken);
        var verbatim = await new NarrationChecks(steps, "Testiny", "update it").NarratedStepsAsync(TestNarration.Parse("Annotations/SampleTests.cs", source, References.Instance.NormalizeCaseId), cancellationToken);

        await Assert.That(testiny).IsEmpty();
        await Assert.That(verbatim).IsEquivalentTo(["SampleTests.Narrated (Tests/Annotations/SampleTests.cs:3): case TC-7 is not in Testiny; update it."]);
    }

    // A case system whose cases are files at hand (repository mode): the tests' ids are its CanonicalCaseId's, so a test
    // that links an alias is checked against its case, and without a snapshot the files have every case of the tests.
    [Test]
    public async Task NarratedStepsAndLinkedCases_FollowTheCaseFiles_AlsoForAnAlias(CancellationToken cancellationToken)
    {
        const string source = """
            public sealed class SampleTests
            {
                [Test]
                [TestCase(491)]
                public async Task Aliased()
                {
                    await Step(1, "Open");
                    await Step(2, "Save");
                }

                [Test]
                [TestCase("SMP-NAR-09")]
                [TestCase("")]
                public async Task Missing() { }
            }
            """;
        var files = new LocalCases(("SMP-NAR-01", 2, "491"));
        var tests = TestNarration.Parse("Annotations/SampleTests.cs", source, id => files.FindCaseId(id) ?? References.Instance.NormalizeCaseId(id));
        var checks = new NarrationChecks(files, "the Local case files", "add its case file");

        var steps = await checks.NarratedStepsAsync(tests, cancellationToken);
        var linked = await checks.LinkedCasesAsync(tests, cancellationToken);

        await Assert.That(tests[0].Cases).IsEquivalentTo(["SMP-NAR-01"]);
        await Assert.That(steps).IsEmpty();
        await Assert.That(linked).IsEquivalentTo(
        [
            "SampleTests.Missing (Tests/Annotations/SampleTests.cs:11): case SMP-NAR-09 is not in the Local case files; add its case file.",
            "SampleTests.Missing (Tests/Annotations/SampleTests.cs:11): a [TestCase] has no id.",
        ]);
    }

    [Test]
    public async Task NarratedAreas_AskForTheCaseAndTheSteps_OfEveryTestOfTheArea()
    {
        var tests = TestNarration.Parse("Annotations/SampleTests.cs", Source, References.Instance.NormalizeCaseId);

        var problems = NarrationChecks.NarratedAreas(tests, new HashSet<string>(StringComparer.Ordinal) { "Annotations" });
        var elsewhere = NarrationChecks.NarratedAreas(tests, new HashSet<string>(StringComparer.Ordinal) { "Graph" });

        await Assert.That(problems).IsEquivalentTo(
        [
            "SampleTests.Silent (Tests/Annotations/SampleTests.cs:35): Tests/Annotations is narrated, so its case SMP-NAR-04 needs Step(n, \"…\") per step.",
            "SampleTests.Unlinked (Tests/Annotations/SampleTests.cs:39): Tests/Annotations is narrated, so the test links its case with [TestCase(id)] and narrates it with Step(n, \"…\") per step.",
        ]);
        await Assert.That(elsewhere).IsEmpty();
    }

    [Test]
    public async Task SnapshotCases_NameEveryCaseThatIsMissingMisplacedOrSpare()
    {
        const string source = """
            public sealed class SampleTests
            {
                [Test]
                [TestCase("TC-1")]
                public async Task First() { }

                [Test]
                [TestCase("TC-2")]
                [TestCase("")]
                public async Task Second() { }

                [Test]
                [TestCase("TC-3")]
                public async Task Third() { }
            }
            """;
        var tests = TestNarration.Parse("Annotations/SampleTests.cs", source, TestinyReporterProvider.Instance.NormalizeCaseId);
        var snapshot = Snapshot(
            new CaseStepsSnapshot.Case("1", "SampleTests.First", [new CaseStepsSnapshot.Step(1, "Open", null)]),
            new CaseStepsSnapshot.Case("2", "SampleTests.Other", [new CaseStepsSnapshot.Step(1, "Open", "Shown")]),
            new CaseStepsSnapshot.Case("9", "SampleTests.Gone", []));

        var problems = NarrationChecks.SnapshotCases(tests, snapshot);

        await Assert.That(problems).IsEquivalentTo(
        [
            "SampleTests.Second (Tests/Annotations/SampleTests.cs:7): case-steps.json gives case 2 to SampleTests.Other.",
            "SampleTests.Third (Tests/Annotations/SampleTests.cs:12): case 3 is not in case-steps.json.",
            "case-steps.json: case 9 (SampleTests.Gone) has no test.",
            "case-steps.json: case 9 (SampleTests.Gone) has no steps.",
            $"Update the snapshot: {NarrationChecks.UpdateSnapshot}",
            "SampleTests.Second (Tests/Annotations/SampleTests.cs:7): a [TestCase] has no id.",
        ]);
    }

    // A variant is a test with its case: the method's steps are checked against the case of each variant, and a problem
    // that has only a file and a line (a step number the check cannot read) is reported once.
    [Test]
    public async Task NarratedSteps_FollowTheCaseOfEachVariant(CancellationToken cancellationToken)
    {
        const string source = """
            public sealed class SampleTests
            {
                [Test]
                [MethodDataSource(nameof(Kinds))]
                public async Task Restore(SampleModel model)
                {
                    await Step(1, "Open");
                    await Step(2, "Restore");
                    await Step(Next(), "Again");
                }
            }
            """;
        const string models = """
            {
              "Restore": [
                { "$name": "two", "$case": "SMP-NAR-01", "kind": "two" },
                { "$name": "three", "$case": "SMP-NAR-02", "kind": "three" },
              ],
            }
            """;
        var tests = TestNarration.Parse("Annotations/SampleTests.cs", source, References.Instance.NormalizeCaseId, name => name == "SampleTests" ? models : null);
        var checks = new NarrationChecks(new MemoryStepSource(("SMP-NAR-01", 2), ("SMP-NAR-02", 3)), "the case files", "add its file");

        var problems = await checks.NarratedStepsAsync(tests, cancellationToken);

        await Assert.That(problems).IsEquivalentTo(
        [
            "Annotations/SampleTests.cs:9: Step(…, \"Again\") has a number the check cannot read; give it as a literal or a constant.",
            "SampleTests.Restore(three) (Tests/Annotations/SampleTests.cs:3): the steps are 1, 2; case SMP-NAR-02 has 3 steps, so they are 1, 2, 3.",
        ]);
    }

    // The snapshot names a case's test by its Name, or by its MethodName when several variants of the method share the
    // case; the check takes both, and no other name.
    [Test]
    public async Task SnapshotCases_TakeAVariantsNameOrItsMethods()
    {
        const string source = """
            [TestCase("TC-3")]
            public sealed class SampleTests
            {
                [Test]
                [MethodDataSource(nameof(Kinds))]
                public async Task Restore(SampleModel model) { }
            }
            """;
        const string models = """
            {
              "Restore": [
                { "$name": "type", "$case": "TC-1", "kind": "type" },
                { "$name": "annotation", "$case": 2, "kind": "annotation" },
                { "$name": "descendant", "kind": "descendant" },
                { "$name": "kind", "kind": "kind" },
              ],
            }
            """;
        var tests = TestNarration.Parse("Annotations/SampleTests.cs", source, TestinyReporterProvider.Instance.NormalizeCaseId, name => name == "SampleTests" ? models : null);
        var steps = new[] { new CaseStepsSnapshot.Step(1, "Open", null) };

        var named = NarrationChecks.SnapshotCases(tests, Snapshot(
            new CaseStepsSnapshot.Case("1", "SampleTests.Restore(type)", steps),
            new CaseStepsSnapshot.Case("2", "SampleTests.Restore", steps),
            new CaseStepsSnapshot.Case("3", "SampleTests.Restore", steps)));
        var misnamed = NarrationChecks.SnapshotCases(tests, Snapshot(
            new CaseStepsSnapshot.Case("1", "SampleTests.Restore(annotation)", steps),
            new CaseStepsSnapshot.Case("2", "SampleTests.Restore(annotation)", steps),
            new CaseStepsSnapshot.Case("3", "SampleTests.Restore", steps)));

        await Assert.That(named).IsEmpty();
        await Assert.That(misnamed).IsEquivalentTo(
        [
            "SampleTests.Restore(type) (Tests/Annotations/SampleTests.cs:4): case-steps.json gives case 1 to SampleTests.Restore(annotation).",
            $"Update the snapshot: {NarrationChecks.UpdateSnapshot}",
        ]);
    }

    [Test]
    public async Task TheSnapshot_NamesItsCaseSystem_AndIsAStepSourceOfIt(CancellationToken cancellationToken)
    {
        var files = new MockFileSystem();
        Snapshot(new CaseStepsSnapshot.Case("1", "SampleTests.First", [new CaseStepsSnapshot.Step(1, "Open", "Shown"), new CaseStepsSnapshot.Step(2, "Save", null)]))
            .Write(files, "/case-steps.json");

        var snapshot = CaseStepsSnapshot.Read(files, "/case-steps.json");
        var steps = snapshot.StepSource();

        await Assert.That(files.File.ReadAllText("/case-steps.json")).StartsWith("{\n  \"system\": \"Testiny\",\n  \"project\": 1,\n");
        await Assert.That(snapshot.System).IsEqualTo("Testiny");
        await Assert.That(steps.System).IsEqualTo("Testiny");
        await Assert.That(await steps.GetStepsAsync("1", cancellationToken)).IsEquivalentTo([new TestCaseStep(1, "Open", "Shown"), new TestCaseStep(2, "Save", null)]);
        await Assert.That(await steps.GetCaseAsync("2", cancellationToken)).IsNull();
        await Assert.That(await steps.GetStepsAsync("2", cancellationToken)).IsEmpty();
    }

    [Test]
    public async Task TheCommittedSnapshot_NamesACaseSystemOfTheSuite()
    {
        var fileSystem = new FileSystem();
        if (NarrationTests.FindRepository(fileSystem) is not { } repository)
        {
            Skip.Test("The test assembly runs outside the repository, so case-steps.json is not at hand.");
            return;
        }

        var snapshot = CaseStepsSnapshot.Read(fileSystem, fileSystem.Path.Combine(repository, CaseStepsSnapshot.RepositoryPath));

        await Assert.That(snapshot.System).IsNotNull();
        await Assert.That(ToolSettings.Provider(snapshot.System!) is ITestCaseStepSourceProvider).IsTrue();
    }

    private static CaseStepsSnapshot Snapshot(params CaseStepsSnapshot.Case[] cases)
    {
        return new CaseStepsSnapshot("Testiny", 1, "2026-12-19", cases);
    }

    // A case system whose ids are references, such as SMP-NAR-01: the default NormalizeCaseId, the trimmed id.
    private sealed class References : ITestManagementProvider
    {
        public static readonly ITestManagementProvider Instance = new References();

        public string System => "References";
    }

    // Case files in memory, as repository mode's: each id with that many steps and an alias.
    private sealed class LocalCases(params (string Id, int Steps, string Alias)[] cases) : ILocalTestCaseStepSource
    {
        private readonly MemoryStepSource steps = new([.. cases.Select(item => (item.Id, item.Steps))]);

        public string System => "Local";

        public string? FindCaseId(string id)
        {
            var trimmed = id.Trim();
            return cases.FirstOrDefault(item => item.Id == trimmed || item.Alias == trimmed).Id;
        }

        public Task<IReadOnlyList<TestCaseStep>> GetStepsAsync(string testCaseId, CancellationToken cancellationToken = default)
        {
            return FindCaseId(testCaseId) is { } id ? steps.GetStepsAsync(id, cancellationToken) : Task.FromResult<IReadOnlyList<TestCaseStep>>([]);
        }

        public Task<TestCaseDetails?> GetCaseAsync(string testCaseId, CancellationToken cancellationToken = default)
        {
            return FindCaseId(testCaseId) is { } id ? steps.GetCaseAsync(id, cancellationToken) : Task.FromResult<TestCaseDetails?>(null);
        }
    }

    // Cases in memory: each id with that many steps.
    private sealed class MemoryStepSource(params (string Id, int Steps)[] cases) : ITestCaseStepSource
    {
        public string System => "Memory";

        public Task<IReadOnlyList<TestCaseStep>> GetStepsAsync(string testCaseId, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(Find(testCaseId) is { } found ? Steps(found.Steps) : []);
        }

        public Task<TestCaseDetails?> GetCaseAsync(string testCaseId, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(Find(testCaseId) is { } found ? new TestCaseDetails(found.Id, $"Case {found.Id}", null, Steps(found.Steps)) : null);
        }

        private static IReadOnlyList<TestCaseStep> Steps(int count)
        {
            return [.. Enumerable.Range(1, count).Select(number => new TestCaseStep(number, $"Step {number}", null))];
        }

        private (string Id, int Steps)? Find(string id)
        {
            return cases.Any(item => item.Id == id) ? cases.First(item => item.Id == id) : null;
        }
    }
}
