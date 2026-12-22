using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using _42.Platform.UI.Admin.AutomationTests.Data;
using _42.Platform.UI.Admin.AutomationTests.Tests.Annotations;
using _42.Testing.UI.Automation;
using _42.Testing.UI.Automation.Reporting.Testiny;
using _42.Testing.UI.Automation.Runtime;
using _42.Testing.UI.Automation.Runtime.Data;
using _42.Testing.UI.Automation.Runtime.Models;
using _42.Testing.UI.Automation.Runtime.Models.Diff;
using _42.Testing.UI.Automation.Runtime.Reporting;
using _42.Testing.UI.Automation.Runtime.Settings;
using _42.Testing.UI.Automation.Runtime.TUnit;
using Microsoft.Extensions.Configuration;

namespace _42.Platform.UI.Admin.AutomationTests.Narration;

// The output diff of the suite's recordings, without a target: the report over recordings in memory, read through the
// case system of the recording profile (OutputDiffUpdate), and what the output models hide: the patterns of the
// recording profile (Output:Normalize of testsettings.recording.json, over the committed files) on the RSA keys that
// tests generate, the timers of toasts and the dates of a page, and the names PlatformData gives what it generates.
[Category(PlatformCategories.Narration)]
[Unreported]
public sealed class OutputDiffUpdateTests
{
    private const string Head = "cccccccccccccccccccccccccccccccccccccccc";
    private const string Since = "5ecc948aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

    // Each test of the run that passed against the newest set of its case in the history of OUTPUT_DIFF_SINCE: case 18
    // against the ancestor aaaaaaa, not the newer set of another branch (bbbbbbb) or the head's own set (ccccccc);
    // case 2 is the same, case 64 has no recording, and the recordings of case 67 cannot be read. The base's ancestry is
    // asked for the branch's start, and the head's own commit never.
    [Test]
    public async Task TheReport_ComparesEachTestThatPassed_WithTheNewestRecordingOfItsCase_OnTheBranch(CancellationToken cancellationToken)
    {
        const string compact = nameof(AnnotationBulkCreateTests.BulkCreate_CompactLines_CreatesMissingAncestors);
        const string grid = nameof(AnnotationBulkCreateTests.Annotations_CreateResponsibility_AppearsInGrid);
        var files = new MockFileSystem();
        var run = MockUnixSupport.Path(@"C:\recordings\run");
        var artifacts = files.Path.Combine(run, "artifacts");
        WriteHead(files, artifacts, "case-18", Model(compact, "18", "  - row \"<rst-1>.<part-1>\""));
        WriteHead(files, artifacts, "case-2", Model(grid, "2", "  - row \"<rst-1>\""));
        WriteHead(files, artifacts, "case-64", Model(nameof(AnnotationBulkCreateTests.BulkCreate_ReviewProblems_BlockUntilRemoved), "64", "  - row \"<rst-1>\""));
        WriteHead(files, artifacts, "case-67", Model(nameof(AnnotationBulkCreateTests.BulkCreate_DeletedKey_OffersRestore), "67", "  - row \"<rst-1>\""));
        var recordings = new RecordingsInMemory()
            .Add("18", "20261222", "ccccccc", Model(compact, "18", "  - row \"<rst-1>.<part-1>\""))
            .Add("18", "20261221", "bbbbbbb", Model(compact, "18", "  - row \"<rst-1>.<part-1>\""))
            .Add("18", "20261219", "aaaaaaa", Model(compact, "18", "  - row \"<rst-1>\""))
            .Add("2", "20261219", "aaaaaaa", Model(grid, "2", "  - row \"<rst-1>\""))
            .Failing("67");
        var ancestry = new AncestryOf(new Dictionary<string, CommitAncestry> { ["aaaaaaa"] = CommitAncestry.Ancestor, ["bbbbbbb"] = CommitAncestry.NotAncestor });
        var variables = new Dictionary<string, string?>
        {
            [OutputDiffReport.ArtifactsVariable] = artifacts,
            [OutputDiffReport.HeadVariable] = Head,
            [OutputDiffReport.OutputVariable] = run,
            [OutputDiffReport.SinceVariable] = Since,
        };

        var report = await OutputDiffReport.RunAsync(files, () => CaseSystem.Resolve(RecordingSettings(), new RecordingsSetup(recordings)), ancestry, variables.GetValueOrDefault, cancellationToken);

        await Assert.That(report.Tests.Select(entry => $"{entry.Test} {entry.Case} {entry.Layout} {entry.Status} {entry.Base}")).IsEquivalentTo(
        [
            "AnnotationBulkCreateTests.Annotations_CreateResponsibility_AppearsInGrid 2 desktop Same case-2-20261219-aaaaaaa",
            "AnnotationBulkCreateTests.BulkCreate_CompactLines_CreatesMissingAncestors 18 desktop Changed case-18-20261219-aaaaaaa",
            "AnnotationBulkCreateTests.BulkCreate_DeletedKey_OffersRestore 67 desktop Unread ",
            "AnnotationBulkCreateTests.BulkCreate_ReviewProblems_BlockUntilRemoved 64 desktop New ",
        ]);
        await Assert.That(ancestry.Asked).IsEquivalentTo([("bbbbbbb", Since), ("aaaaaaa", Since)]);
        await Assert.That(files.File.Exists(files.Path.Combine(run, OutputDiffReport.JsonFileName))).IsTrue();
        await Assert.That(files.File.ReadAllText(files.Path.Combine(run, OutputDiffReport.MarkdownFileName)))
            .Contains("<code>AnnotationBulkCreateTests.BulkCreate_CompactLines_CreatesMissingAncestors</code>");
        await Assert.That(OutputDiffUpdate.Summary(report)).IsEqualTo($"""
            The output of 4 test(s) of {Head}: 1 same, 1 changed, 1 new, 1 not compared.
              AnnotationBulkCreateTests.BulkCreate_CompactLines_CreatesMissingAncestors, desktop, case 18: 1 change(s) against case-18-20261219-aaaaaaa
              AnnotationBulkCreateTests.BulkCreate_DeletedKey_OffersRestore, desktop, case 67: not compared: the recordings of case 67 cannot be read: Testiny answered 503.
            """.ReplaceLineEndings());
    }

    [Test]
    public async Task ThePatternsOfTheRecordingProfile_HideAGeneratedPemKey()
    {
        var pem = PlatformData.RsaPublicKeyPem();

        var normalized = Normalize($"- textbox \"Public key\": {pem}\n- button \"Save\"");

        await Assert.That(normalized).IsEqualTo("- textbox \"Public key\": <public-key>\n- button \"Save\"");
    }

    [Test]
    public async Task ThePatternsOfTheRecordingProfile_HideTheNumbersOfAGeneratedJwk()
    {
        var data = new PlatformData(new SeededData(7, nameof(OutputDiffUpdateTests)), "20261222-101500-abcd");

        var jwk = Normalize(PlatformData.RsaPublicJwk());
        var jwks = Normalize(data.PublicRsaJwks());

        await Assert.That(jwk).IsEqualTo("""{"kty":"RSA","n":"<key>","e":"AQAB"}""");
        await Assert.That(jwks).Contains("\"n\":\"<key>\",\"e\":\"AQAB\"");
        await Assert.That(Regex.IsMatch(jwks, "[A-Za-z0-9_-]{300,}")).IsFalse();
    }

    // A toast's timer counts down from the moment it shows and is gone while the toast closes, so a step that ends a
    // moment later shows another value or none: the toast shows the same without it.
    [Test]
    public async Task ThePatternsOfTheRecordingProfile_HideTheTimerOfAToast()
    {
        const string Toast = "- region \"Notifications (F8)\":\n  - list:\n    - listitem:\n      - text: Annotation saved\n      - button \"Close\"";

        var open = Normalize($"{Toast}\n      - progressbar \"93%\"\n    - listitem:\n      - text: Label added\n      - button \"Undo\"\n      - button \"Close\"\n      - progressbar \"9%\"");
        var closing = Normalize($"{Toast}\n    - listitem:\n      - text: Label added\n      - button \"Undo\"\n      - button \"Close\"");
        var progress = Normalize("- progressbar \"40%\"");

        await Assert.That(open).IsEqualTo(closing);
        await Assert.That(open).DoesNotContain("progressbar");
        await Assert.That(progress).IsEqualTo("- progressbar \"40%\"");
    }

    // The mock computes some dates from today, such as the end of a deleted annotation's 90 days; a run's id and longer
    // numbers keep their digits.
    [Test]
    public async Task ThePatternsOfTheRecordingProfile_HideADate()
    {
        var normalized = Normalize("- text: <sbt-1> deleted Restorable from Deleted until 2027-03-22.\n- text: at-20261222-014105-k3x9 12026-12-22 2026-12-220");

        await Assert.That(normalized).IsEqualTo("- text: <sbt-1> deleted Restorable from Deleted until <date>.\n- text: at-20261222-014105-k3x9 12026-12-22 2026-12-220");
    }

    [Test]
    public async Task PlatformData_NamesEachKindItGenerates_InTheOrderOfTheCalls()
    {
        var placeholders = new PlaceholderMap();
        var data = new PlatformData(new SeededData(7, nameof(OutputDiffUpdateTests)), "20261222-101500-abcd", "example.test", placeholders);

        var responsibility = data.AnnotationKey(PlatformData.Responsibility);
        string[] names = [data.OrganizationKey(), data.ProjectKey(), data.ViewName(), data.MachineName(), data.AnnotationPart(), data.KeyValueKey(), data.LabelName(), data.RecipientId(), data.Email()];
        var title = data.Title();

        await Assert.That(string.Join(' ', placeholders.Values.Keys))
            .IsEqualTo("<part-1> <rst-1> <org-1> <prj-1> <view-1> <mach-1> <part-2> <kv-1> <label-1> <recipient-1> <email-1>");
        await Assert.That(string.Join(' ', placeholders.Values.Values))
            .IsEqualTo(string.Join(' ', [responsibility.Split('.')[1], responsibility, .. names]));
        await Assert.That(placeholders.Values.Values).DoesNotContain(title);
    }

    // The text as an output model normalizes it after the placeholders: each pattern of the recording profile in its
    // order (no option of the model's changes these patterns). The patterns alone: OutputModel builds its steps
    // internally, and the order of the redaction, the placeholders, <time> and <guid> before them is the library's test.
    private static string Normalize(string text)
    {
        foreach (var normalizer in RecordingSettings().Output.Normalize)
        {
            text = Regex.Replace(text, normalizer.Pattern, normalizer.Replacement, RegexOptions.None, TimeSpan.FromSeconds(1));
        }

        return text;
    }

    // The output model of a passed attempt of a test of AnnotationBulkCreateTests on the desktop layout, with its case and
    // the last line of the grid's snapshot in step 6.
    private static OutputModelFile Model(string method, string caseId, string row)
    {
        var className = typeof(AnnotationBulkCreateTests).FullName!;
        var test = new ModelTest(TestIdentityFactory.CreateId("42.Platform.UI.Admin.AutomationTests", className, method, null), className, method, method, null, [new TestCaseLink(caseId, null)]);
        var aria = new JsonObject { ["kind"] = "aria", ["aria"] = new JsonArray("- grid \"Annotations\":", row) };
        return new OutputModelFile(test, 1, OutputModelFile.DesktopLayout, TestOutcome.Passed, [new OutputStep(6, 6, "Review the created annotations", new JsonObject { ["annotations"] = aria })]);
    }

    private static void WriteHead(MockFileSystem files, string artifacts, string folder, OutputModelFile model)
    {
        files.AddFile(files.Path.Combine(artifacts, "20261222-101500-abcd", folder, OutputModelFile.FileName), new MockFileData(model.Write()));
    }

    // The committed testsettings.json and testsettings.recording.json of the test assembly, without the user secrets and
    // the environment.
    private static UiAutomationSettings RecordingSettings()
    {
        IFileSystem disk = new FileSystem();
        var files = new MockFileSystem();
        var directory = MockUnixSupport.Path(@"C:\suite\bin");
        foreach (var name in new[] { "testsettings.json", "testsettings.recording.json" })
        {
            files.AddFile(files.Path.Combine(directory, name), new MockFileData(disk.File.ReadAllText(disk.Path.Combine(AppContext.BaseDirectory, name))));
        }

        return UiAutomationSettingsLoader.Load(new UiAutomationSettingsOptions
        {
            BaseDirectory = directory,
            FileSystem = files,
            Profile = ToolSettings.DefaultProfile,
            EnvironmentVariables = new Dictionary<string, string?>(),
        });
    }

    // The ancestry of each commit by its answers, Unknown for any other; every ask is kept.
    private sealed class AncestryOf(IReadOnlyDictionary<string, CommitAncestry> answers) : ICommitAncestry
    {
        public List<(string Commit, string Head)> Asked { get; } = [];

        public CommitAncestry Of(string commit, string head)
        {
            Asked.Add((commit, head));
            return answers.GetValueOrDefault(commit, CommitAncestry.Unknown);
        }
    }

    // The published sets of Testiny's cases in memory, newest first as a source lists them: each with its output model
    // and its video. The listing of a failing case throws.
    private sealed class RecordingsInMemory : ITestRecordingSource
    {
        private readonly List<(string CaseId, RecordingSetFile File, string Content)> files = [];
        private readonly HashSet<string> failing = new(StringComparer.Ordinal);

        public string System => "Testiny";

        public RecordingsInMemory Add(string caseId, string date, string commit, OutputModelFile output)
        {
            var baseName = $"case-{caseId}-{date}-{commit}";
            AddFile(caseId, $"{baseName}{RecordingSetFiles.Output.Suffix}", output.Write());
            AddFile(caseId, $"{baseName}{RecordingSetFiles.Video.Suffix}", "webm");
            return this;
        }

        public RecordingsInMemory Failing(string caseId)
        {
            failing.Add(caseId);
            return this;
        }

        public Task<IReadOnlyList<RecordingSet>> ListAsync(string caseId, CancellationToken cancellationToken = default)
        {
            if (failing.Contains(caseId))
            {
                throw new HttpRequestException("Testiny answered 503.");
            }

            return Task.FromResult(RecordingSet.Group(System, caseId, files.Where(item => item.CaseId == caseId).Select(item => item.File)));
        }

        public Task<Stream> OpenAsync(RecordingSetFile file, CancellationToken cancellationToken = default)
        {
            var content = files.Single(item => item.File.Locator == file.Locator).Content;
            return Task.FromResult<Stream>(new MemoryStream(Encoding.UTF8.GetBytes(content), writable: false));
        }

        private void AddFile(string caseId, string name, string content)
        {
            var file = RecordingSetFile.FromName(name, content.Length, $"{caseId}/{name}") ?? throw new InvalidOperationException($"{name} is no name of a set.");
            files.Add((caseId, file, content));
        }
    }

    // The suite's case system as the recording profile configures it, Testiny, with its recordings in memory: the
    // provider normalizes case ids as Testiny's does, and reads no case.
    private sealed class RecordingsSetup(ITestRecordingSource recordings) : IUiAutomationSetup
    {
        public string ReadmeHint => "docs/Platform/UI.Admin.AutomationTests/automation-tests.md";

        public IReadOnlyList<ITestManagementProvider> TestManagementProviders { get; } = [new RecordingsProvider(recordings)];
    }

    private sealed class RecordingsProvider(ITestRecordingSource recordings) : ITestCaseStepSourceProvider, ITestRecordingSourceProvider
    {
        public string System => TestinyReporterProvider.Instance.System;

        public string? NormalizeCaseId(string id)
        {
            return TestinyReporterProvider.Instance.NormalizeCaseId(id);
        }

        public ITestCaseStepSource CreateStepSource(IServiceProvider services, IConfiguration section)
        {
            throw new NotSupportedException("The output diff reads no case.");
        }

        public ITestRecordingSource CreateRecordingSource(IServiceProvider services, IConfiguration section)
        {
            return recordings;
        }
    }
}
