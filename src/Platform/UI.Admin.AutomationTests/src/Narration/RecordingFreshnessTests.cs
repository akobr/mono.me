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

    [Test]
    public async Task TheNewestCompleteSet_OfTheSource_IsCurrent(CancellationToken cancellationToken)
    {
        var recordings = new FakeRecordings("Testiny")
            .Add("12", "20261219", "aaaaaaa", Current, video: true)
            .Add("12", "20261201", "bbbbbbb", "sha256:old", video: true);

        await Assert.That(await RecordingFreshness.CheckAsync(recordings, "12", Current, cancellationToken)).IsNull();
        await Assert.That(recordings.Opened).IsEquivalentTo(["case-12-20261219-aaaaaaa.timeline.json"]);
    }

    [Test]
    public async Task TheNewestCompleteSet_OfAnOlderSource_IsAWarning_NamingItsTimeline(CancellationToken cancellationToken)
    {
        var recordings = new FakeRecordings("Testiny")
            .Add("12", "20261219", "aaaaaaa", "sha256:old", video: true)
            .Add("12", "20261201", "bbbbbbb", Current, video: true);

        var problem = await RecordingFreshness.CheckAsync(recordings, "12", Current, cancellationToken);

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

        await Assert.That(await RecordingFreshness.CheckAsync(recordings, "12", Current, cancellationToken))
            .IsEqualTo("The newest recording of Testiny case 12 (case-12-20261219-aaaaaaa.timeline.json) is of an older version of the test.");
    }

    [Test]
    public async Task ASetWithoutItsVideo_DoesNotCount(CancellationToken cancellationToken)
    {
        var incomplete = new FakeRecordings("Testiny").Add("12", "20261219", "aaaaaaa", Current, video: false);
        var older = new FakeRecordings("Testiny")
            .Add("12", "20261219", "aaaaaaa", "sha256:interrupted", video: false)
            .Add("12", "20261201", "bbbbbbb", Current, video: true);

        await Assert.That(await RecordingFreshness.CheckAsync(incomplete, "12", Current, cancellationToken)).IsEqualTo("Testiny case 12 has no complete recording yet.");
        await Assert.That(await RecordingFreshness.CheckAsync(older, "12", Current, cancellationToken)).IsNull();
        await Assert.That(older.Opened).IsEquivalentTo(["case-12-20261201-bbbbbbb.timeline.json"]);
    }

    [Test]
    public async Task ACaseWithoutSets_HasNoCompleteRecording_InTheWordsOfItsSystem(CancellationToken cancellationToken)
    {
        var problem = await RecordingFreshness.CheckAsync(new FakeRecordings("Repository"), "SMP-REC-01", Current, cancellationToken);

        await Assert.That(problem).IsEqualTo("Repository case SMP-REC-01 has no complete recording yet.");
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
            cancellationToken);

        await Assert.That(warnings).IsEquivalentTo(
        [
            $"::warning file={RecordingSelector.ProjectFolder}/Tests/Annotations/SampleTests.cs,line=3,title=Recording of SampleTests.Recorded::Testiny case 12 has no complete recording yet. Record it: {RecordingFreshness.RecordCommand}",
        ]);
        await Assert.That(recordings.Listed).IsEquivalentTo(["12", "13"]);
    }

    // The sets of a case system's cases in memory, newest first as a source lists them; each set has a timeline with its
    // source hash and, when it is complete, its video. It records what was listed and opened.
    private sealed class FakeRecordings(string system) : ITestRecordingSource
    {
        private readonly List<(string CaseId, RecordingSetFile File, string Content)> files = [];

        public string System { get; } = system;

        public List<string> Listed { get; } = [];

        public List<string> Opened { get; } = [];

        public FakeRecordings Add(string caseId, string date, string commit, string sourceHash, bool video)
        {
            return AddSet(caseId, date, commit, $$"""{ "test": { "sourceHash": "{{sourceHash}}" } }""", video);
        }

        public FakeRecordings AddSet(string caseId, string date, string commit, string timeline, bool video)
        {
            var baseName = $"case-{caseId}-{date}-{commit}";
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
