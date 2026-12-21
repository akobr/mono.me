using System.Text;
using _42.Testing.UI.Automation;
using _42.Testing.UI.Automation.Reporting.Testiny;
using _42.Testing.UI.Automation.Runtime.TUnit;

namespace _42.Platform.UI.Admin.AutomationTests.Narration;

// The freshness check of recordings (RecordingFreshness) against recordings in memory: a fake recording source of a case
// system, no Testiny service.
[Category(PlatformCategories.Narration)]
[Unreported]
public sealed class RecordingFreshnessTests
{
    private const string Current = "sha256:current";

    // The declarations that changed since each commit of the tests' sets: none since aaaaaaa and ccccccc, App.WaitForReadyAsync
    // since bbbbbbb; git knows no other commit.
    private static readonly Func<string, IReadOnlySet<string>?> SinceCommits = commit => commit switch
    {
        "aaaaaaa" or "ccccccc" => new HashSet<string>(StringComparer.Ordinal),
        "bbbbbbb" => new HashSet<string>(StringComparer.Ordinal) { "App.WaitForReadyAsync", "SamplePage.Title" },
        _ => null,
    };

    // No declaration changed since any commit.
    private static readonly Func<string, IReadOnlySet<string>?> NoChange = _ => new HashSet<string>(StringComparer.Ordinal);

    [Test]
    public async Task TheNewestCompleteSet_OfTheSource_IsCurrent(CancellationToken cancellationToken)
    {
        var recordings = new FakeRecordings("Testiny")
            .Add("12", "20261219", "aaaaaaa", Current, video: true)
            .Add("12", "20261201", "bbbbbbb", "sha256:old", video: true);

        await Assert.That(await RecordingFreshness.CheckAsync(recordings, "12", Selected(Current), NoChange, cancellationToken)).IsNull();
        await Assert.That(recordings.Opened).IsEquivalentTo(["case-12-20261219-aaaaaaa.timeline.json"]);
    }

    [Test]
    public async Task TheNewestCompleteSet_OfAnOlderSource_IsAWarning_NamingItsTimeline(CancellationToken cancellationToken)
    {
        var recordings = new FakeRecordings("Testiny")
            .Add("12", "20261219", "aaaaaaa", "sha256:old", video: true)
            .Add("12", "20261201", "bbbbbbb", Current, video: true);

        var problem = await RecordingFreshness.CheckAsync(recordings, "12", Selected(Current), NoChange, cancellationToken);

        await Assert.That(problem).IsEqualTo("The newest recording of Testiny case 12 (case-12-20261219-aaaaaaa.timeline.json) is of an older version of the test.");
    }

    // A timeline of another shape, such as one that a person uploaded, is no failure of the check.
    [Test]
    [Arguments("[]")]
    [Arguments("""{ "test": "Recorded" }""")]
    [Arguments("""{ "test": { "sourceHash": 12 } }""")]
    [Arguments("""{ "test": { "name": "Recorded" } }""")]
    public async Task ATimelineWithoutASourceHash_IsOfAnOlderVersion(string timeline, CancellationToken cancellationToken)
    {
        var recordings = new FakeRecordings("Testiny").AddSet("12", "20261219", "aaaaaaa", timeline, video: true);

        await Assert.That(await RecordingFreshness.CheckAsync(recordings, "12", Selected(Current), NoChange, cancellationToken))
            .IsEqualTo("The newest recording of Testiny case 12 (case-12-20261219-aaaaaaa.timeline.json) is of an older version of the test.");
    }

    [Test]
    public async Task ASetWithoutItsVideo_DoesNotCount(CancellationToken cancellationToken)
    {
        var incomplete = new FakeRecordings("Testiny").Add("12", "20261219", "aaaaaaa", Current, video: false);
        var older = new FakeRecordings("Testiny")
            .Add("12", "20261219", "aaaaaaa", "sha256:interrupted", video: false)
            .Add("12", "20261201", "bbbbbbb", Current, video: true);

        await Assert.That(await RecordingFreshness.CheckAsync(incomplete, "12", Selected(Current), NoChange, cancellationToken)).IsEqualTo("Testiny case 12 has no complete recording yet.");
        await Assert.That(await RecordingFreshness.CheckAsync(older, "12", Selected(Current), NoChange, cancellationToken)).IsNull();
        await Assert.That(older.Opened).IsEquivalentTo(["case-12-20261201-bbbbbbb.timeline.json"]);
    }

    [Test]
    public async Task ACaseWithoutSets_HasNoCompleteRecording_InTheWordsOfItsSystem(CancellationToken cancellationToken)
    {
        var problem = await RecordingFreshness.CheckAsync(new FakeRecordings("Repository"), "SMP-REC-01", Selected(Current), NoChange, cancellationToken);

        await Assert.That(problem).IsEqualTo("Repository case SMP-REC-01 has no complete recording yet.");
    }

    // A variant's set is the set of the variant: another variant's set, and a set of the method without one, do not count.
    [Test]
    public async Task TheSetOfAVariant_IsTheVariants(CancellationToken cancellationToken)
    {
        var recordings = new FakeRecordings("Testiny")
            .Add("12", "20261219", "aaaaaaa", Current, video: true, variant: "annotation")
            .Add("12", "20261218", "aaaaaaa", Current, video: true)
            .Add("12", "20261201", "bbbbbbb", "sha256:old", video: true, variant: "type");

        await Assert.That(await RecordingFreshness.CheckAsync(recordings, "12", Selected(Current, "type"), NoChange, cancellationToken))
            .IsEqualTo("The newest recording of Testiny case 12 (case-12-20261201-bbbbbbb-type.timeline.json) is of an older version of the test.");
        await Assert.That(await RecordingFreshness.CheckAsync(recordings, "12", Selected(Current, "annotation"), NoChange, cancellationToken)).IsNull();
        await Assert.That(await RecordingFreshness.CheckAsync(recordings, "12", Selected(Current, "descendant"), NoChange, cancellationToken))
            .IsEqualTo("Testiny case 12 has no complete recording of the variant descendant yet.");
        await Assert.That(await RecordingFreshness.CheckAsync(recordings, "12", Selected(Current), NoChange, cancellationToken)).IsNull();
        await Assert.That(recordings.Opened).IsEquivalentTo(["case-12-20261201-bbbbbbb-type.timeline.json", "case-12-20261219-aaaaaaa-annotation.timeline.json", "case-12-20261218-aaaaaaa.timeline.json"]);
    }

    // A test that reaches changed code: its set is current when none of its members changed since the set's commit, old
    // when one did (at most three named), and may be old when git does not know the commit.
    [Test]
    public async Task ASetOfATestWithMembers_IsCheckedAgainstTheChangesSinceItsCommit(CancellationToken cancellationToken)
    {
        var after = new FakeRecordings("Testiny").Add("12", "20261219", "aaaaaaa", Current, video: true);
        var before = new FakeRecordings("Testiny").Add("12", "20261219", "bbbbbbb", Current, video: true);
        var unknown = new FakeRecordings("Testiny").Add("12", "20261219", "1a2b3c4", Current, video: true);
        var members = Selected(Current, null, "App.WaitForReadyAsync", "SamplePage.Filter", "SamplePage.Title");

        await Assert.That(await RecordingFreshness.CheckAsync(after, "12", members, SinceCommits, cancellationToken)).IsNull();
        await Assert.That(await RecordingFreshness.CheckAsync(before, "12", members, SinceCommits, cancellationToken))
            .IsEqualTo("The newest recording of Testiny case 12 (case-12-20261219-bbbbbbb.timeline.json) is older than the change of App.WaitForReadyAsync, SamplePage.Title.");
        await Assert.That(await RecordingFreshness.CheckAsync(before, "12", Selected(Current, null, "SamplePage.Filter"), SinceCommits, cancellationToken)).IsNull();
        await Assert.That(await RecordingFreshness.CheckAsync(unknown, "12", members, SinceCommits, cancellationToken))
            .IsEqualTo("The newest recording of Testiny case 12 (case-12-20261219-1a2b3c4.timeline.json) is of commit 1a2b3c4, which is not in this repository, so it may show older code.");

        // A test without members is checked by its source hash alone, whatever its set's commit.
        await Assert.That(await RecordingFreshness.CheckAsync(unknown, "12", Selected(Current), SinceCommits, cancellationToken)).IsNull();
    }

    // The tests that only use changed code share one annotation without a file; a test that changed itself keeps its own.
    [Test]
    public async Task Warnings_OfTestsThatUseChangedCode_AreOneAnnotation(CancellationToken cancellationToken)
    {
        var recordings = new FakeRecordings("Testiny");
        var members = new[] { "App.WaitForReadyAsync", "SamplePage.Filter", "SamplePage.Title", "SamplePage.Value" };
        var shared = Enumerable.Range(1, 12)
            .Select(number => new RecordingSelector.SelectedTest(Test($"Shared{number:00}", $"{100 + number}", Current), "uses App.WaitForReadyAsync") { Members = members, Direct = false })
            .ToList();
        var own = new RecordingSelector.SelectedTest(Test("Own", "99", Current), "test changed") { Members = members };
        recordings.Add("101", "20261219", "aaaaaaa", Current, video: true);

        var warnings = await RecordingFreshness.WarningsAsync(recordings, TestinyReporterProvider.Instance.NormalizeCaseId, [own, .. shared], SinceCommits, cancellationToken);
        var one = await RecordingFreshness.WarningsAsync(recordings, TestinyReporterProvider.Instance.NormalizeCaseId, [shared[1]], SinceCommits, cancellationToken);

        await Assert.That(warnings).IsEquivalentTo(
        [
            $"::warning file={RecordingSelector.ProjectFolder}/Tests/Annotations/SampleTests.cs,line=3,title=Recording of SampleTests.Own::Testiny case 99 has no complete recording yet. Record it: {RecordingFreshness.RecordCommand}",
            $"::warning title=Recordings of tests that use changed code::11 tests use changed code (App.WaitForReadyAsync, SamplePage.Filter, SamplePage.Title, …), and their newest recordings do not show it: SampleTests.Shared02, SampleTests.Shared03, SampleTests.Shared04, SampleTests.Shared05, SampleTests.Shared06, SampleTests.Shared07, SampleTests.Shared08, SampleTests.Shared09, SampleTests.Shared10, SampleTests.Shared11, and 1 more. Record them: {RecordingFreshness.RecordCommand}",
        ]);
        await Assert.That(one).IsEquivalentTo(
        [
            $"::warning title=Recordings of tests that use changed code::1 test uses changed code (App.WaitForReadyAsync, SamplePage.Filter, SamplePage.Title, …), and its newest recording does not show it: SampleTests.Shared02. Record them: {RecordingFreshness.RecordCommand}",
        ]);

        // The workflow's summary cuts each line at the first "::" after its title, so no title has a colon.
        await Assert.That(warnings.All(warning => !warning.Split("::")[1].Contains(':', StringComparison.Ordinal))).IsTrue();
    }

    [Test]
    public async Task Warnings_AnnotateTheTest_PerCaseOfTheCaseSystem_AndSkipOtherIds(CancellationToken cancellationToken)
    {
        const string source = """
            public sealed class SampleTests
            {
                [Test]
                [TestCase("TC-12")]
                [TestCase("SMP-REC-01")]
                public async Task Recorded() { }

                [Test]
                [TestCase(13)]
                public async Task Fresh() { }
            }
            """;
        var tests = TestNarration.Parse("Annotations/SampleTests.cs", source, TestinyReporterProvider.Instance.NormalizeCaseId);
        var recorded = tests.Single(test => test.Method == "Recorded");
        var fresh = tests.Single(test => test.Method == "Fresh");
        var recordings = new FakeRecordings("Testiny").Add("13", "20261219", "aaaaaaa", fresh.SourceHash, video: true);

        var warnings = await RecordingFreshness.WarningsAsync(
            recordings,
            TestinyReporterProvider.Instance.NormalizeCaseId,
            [new RecordingSelector.SelectedTest(recorded, "test changed"), new RecordingSelector.SelectedTest(fresh, "new test")],
            NoChange,
            cancellationToken);

        await Assert.That(warnings).IsEquivalentTo(
        [
            $"::warning file={RecordingSelector.ProjectFolder}/Tests/Annotations/SampleTests.cs,line=3,title=Recording of SampleTests.Recorded::Testiny case 12 has no complete recording yet. Record it: {RecordingFreshness.RecordCommand}",
        ]);
        await Assert.That(recordings.Listed).IsEquivalentTo(["12", "13"]);
    }

    private static RecordingSelector.SelectedTest Selected(string sourceHash, string? variant = null, params string[] members)
    {
        return new RecordingSelector.SelectedTest(Test("Recorded", "12", sourceHash) with { Variant = variant }, "test changed") { Members = members };
    }

    private static NarratedTest Test(string method, string caseId, string sourceHash)
    {
        return new NarratedTest("Annotations/SampleTests.cs", 3, "Annotations", "SampleTests", method, [caseId], []) { MethodHash = sourceHash, SourceHash = sourceHash };
    }

    // The sets of a case system's cases in memory, newest first as a source lists them; each set has a timeline with its
    // source hash and, when it is complete, its video. It records what was listed and opened.
    private sealed class FakeRecordings(string system) : ITestRecordingSource
    {
        private readonly List<(string CaseId, RecordingSetFile File, string Content)> files = [];

        public string System { get; } = system;

        public List<string> Listed { get; } = [];

        public List<string> Opened { get; } = [];

        public FakeRecordings Add(string caseId, string date, string commit, string sourceHash, bool video, string? variant = null)
        {
            return AddSet(caseId, date, commit, $$"""{ "test": { "sourceHash": "{{sourceHash}}" } }""", video, variant);
        }

        public FakeRecordings AddSet(string caseId, string date, string commit, string timeline, bool video, string? variant = null)
        {
            var baseName = $"case-{caseId}-{date}-{commit}{(variant is null ? string.Empty : $"-{variant.Replace('-', '_')}")}";
            AddFile(caseId, $"{baseName}{RecordingSetFiles.Timeline.Suffix}", timeline);
            if (video)
            {
                AddFile(caseId, $"{baseName}{RecordingSetFiles.Video.Suffix}", "webm");
            }

            return this;
        }

        public Task<IReadOnlyList<RecordingSet>> ListAsync(string caseId, CancellationToken cancellationToken = default)
        {
            Listed.Add(caseId);
            return Task.FromResult(RecordingSet.Group(System, caseId, files.Where(item => item.CaseId == caseId).Select(item => item.File)));
        }

        public Task<Stream> OpenAsync(RecordingSetFile file, CancellationToken cancellationToken = default)
        {
            Opened.Add(file.Name);
            var content = files.Single(item => item.File.Locator == file.Locator).Content;
            return Task.FromResult<Stream>(new MemoryStream(Encoding.UTF8.GetBytes(content), writable: false));
        }

        private void AddFile(string caseId, string name, string content)
        {
            var file = RecordingSetFile.FromName(name, content.Length, $"{caseId}/{name}") ?? throw new InvalidOperationException($"{name} is no name of a set.");
            files.Add((caseId, file, content));
        }
    }
}
