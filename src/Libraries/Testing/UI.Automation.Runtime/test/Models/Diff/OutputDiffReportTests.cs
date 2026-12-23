using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;
using System.Text;
using System.Text.Json.Nodes;
using _42.Testing.UI.Automation.Runtime.Models;
using _42.Testing.UI.Automation.Runtime.Models.Diff;
using _42.Testing.UI.Automation.Runtime.Reporting;
using _42.Testing.UI.Automation.Runtime.Settings;
using _42.Testing.UI.Automation.Runtime.UnitTests.Fakes;
using Microsoft.Extensions.Configuration;
using Moq;

namespace _42.Testing.UI.Automation.Runtime.UnitTests.Models.Diff;

// The output diff of a run: the head's output models, the base of each test (a published set by its variant, layout,
// commit and ancestry, or an artifacts folder of another run), and the two files it writes.
public sealed class OutputDiffReportTests
{
    private const string HeadCommit = "0123456789abcdef0123456789abcdef01234567";
    private const string Since = "5ecc9480000000000000000000000000000000aa";

    private static readonly string Root = MockUnixSupport.Path(@"C:\run");
    private static readonly string Artifacts = MockUnixSupport.Path(@"C:\run\artifacts");
    private static readonly string Previous = MockUnixSupport.Path(@"C:\previous\artifacts");

    private readonly MockFileSystem files = new();
    private readonly MemorySource source = new();
    private readonly FakeAncestry ancestry = new();
    private readonly Dictionary<string, string?> variables = new()
    {
        [OutputDiffReport.ArtifactsVariable] = Artifacts,
        [OutputDiffReport.HeadVariable] = HeadCommit,
        [OutputDiffReport.OutputVariable] = Root,
    };

    [Theory]
    [InlineData(OutputDiffReport.ArtifactsVariable)]
    [InlineData(OutputDiffReport.HeadVariable)]
    [InlineData(OutputDiffReport.OutputVariable)]
    public async Task RunAsync_ThrowsOnlyForAMissingVariable(string name)
    {
        variables[name] = " ";

        var exception = await Should.ThrowAsync<InvalidOperationException>(() => RunAsync());

        exception.Message.ShouldStartWith($"{name} is not set: ");
    }

    [Fact]
    public async Task RunAsync_ComparesWithAFolder_ByTestIdAndLayout_WithoutACaseSystemOrGit()
    {
        variables[OutputDiffReport.BaseVariable] = Previous;
        WriteHead("Tests.A/Same", Model("Same", "1", "out"));
        WriteHead("Tests.A/Changed", Model("Changed", "2", "new out"));
        WriteHead("Tests.A/Changed-phone", Model("Changed", "2", "out", OutputModelFile.PhoneLayout));
        WriteHead("Tests.A/New", Model("New", "3", "out"));
        Write(Previous, "run-1/Tests.A/Same", Model("Same", "1", "out"));
        Write(Previous, "run-1/Tests.A/Changed", Model("Changed", "2", "old out"));
        Write(Previous, "run-1/Tests.A/Gone", Model("Gone", "4", "out"));

        var report = await OutputDiffReport.RunAsync(files, () => throw new InvalidOperationException("no case system"), new ThrowingAncestry(), Variable);

        report.Head.ShouldBe(HeadCommit);
        report.Tests.Select(entry => (entry.Test, entry.Case, entry.Layout, entry.Status, entry.Base)).ShouldBe(
        [
            ("SampleTests.Changed", "2", null, OutputDiffStatus.Changed, "run-1/Tests.A/Changed"),
            ("SampleTests.Changed", "2", OutputModelFile.PhoneLayout, OutputDiffStatus.New, null),
            ("SampleTests.New", "3", null, OutputDiffStatus.New, null),
            ("SampleTests.Same", "1", null, OutputDiffStatus.Same, "run-1/Tests.A/Same"),
        ]);
        report.Tests[0].Diff.ShouldNotBeNull().Changes.ShouldHaveSingleItem().Path.ShouldBe("$.stdout");
    }

    [Fact]
    public async Task RunAsync_WritesTheJsonAndTheMarkdown()
    {
        variables[OutputDiffReport.BaseVariable] = Previous;
        WriteHead("Tests.A/Changed", Model("Changed", "2", "new out"));
        WriteHead("Tests.A/New", Model("New", "3", "out"));
        Write(Previous, "Tests.A/Changed", Model("Changed", "2", "old out"));

        await RunAsync();

        var json = files.File.ReadAllText(files.Path.Combine(Root, OutputDiffReport.JsonFileName));
        var root = JsonNode.Parse(json)!.AsObject();
        json.ShouldEndWith("}\n");
        json.ShouldNotContain("\r");
        root.Select(pair => pair.Key).ShouldBe(["schema", "head", "leftOut", "tests"]);
        root["leftOut"]!.GetValue<int>().ShouldBe(0);
        root["schema"]!.GetValue<string>().ShouldBe("42.ui-automation.output-diff.v1");
        var changed = root["tests"]![0]!.AsObject();
        changed.Select(pair => pair.Key).ShouldBe(["test", "variant", "case", "layout", "status", "changes", "base", "note"]);
        (changed["status"]!.GetValue<string>(), changed["changes"]!.GetValue<int>()).ShouldBe(("changed", 1));
        root["tests"]![1]!["status"]!.GetValue<string>().ShouldBe("new");
        root["tests"]![1]!["changes"].ShouldBeNull();

        var markdown = files.File.ReadAllText(files.Path.Combine(Root, OutputDiffReport.MarkdownFileName));
        markdown.ShouldStartWith("1 output compared: 1 changed. 1 new (no base).\n\n<details><summary><code>SampleTests.Changed</code> · case 2 · 1 change</summary>");
        markdown.ShouldContain("Compared with `Tests.A/Changed`.");
    }

    [Fact]
    public async Task RunAsync_TakesTheHighestAttemptThatPassed_AndLeavesOutATestThatNeverPassed()
    {
        variables[OutputDiffReport.BaseVariable] = Previous;
        WriteHead("Tests.A/Retried", Model("Retried", "1", "first", attempt: 1, outcome: TestOutcome.Failed));
        WriteHead("Tests.A/Retried/attempt-2", Model("Retried", "1", "out", attempt: 2));
        WriteHead("Tests.A/Retried/attempt-3", Model("Retried", "1", "third", attempt: 3, outcome: TestOutcome.Failed));
        WriteHead("Tests.A/Failed", Model("Failed", "2", "out", outcome: TestOutcome.Failed));
        Write(Previous, "Tests.A/Retried", Model("Retried", "1", "out"));

        var report = await RunAsync();

        var entry = report.Tests.ShouldHaveSingleItem();
        (entry.Test, entry.Status).ShouldBe(("SampleTests.Retried", OutputDiffStatus.Same));
        report.LeftOut.ShouldBe(1);
        files.File.ReadAllText(files.Path.Combine(Root, OutputDiffReport.MarkdownFileName)).ShouldBe("1 output compared: 1 same. 1 left out (test did not pass).\n");
    }

    [Fact]
    public async Task RunAsync_NamesAHeadFileThatCannotBeRead_ByItsFolder()
    {
        variables[OutputDiffReport.BaseVariable] = Previous;
        files.AddFile(files.Path.Combine(Artifacts, "Tests.A", "Broken", OutputModelFile.FileName), new MockFileData("""{ "schema": "42.ui-automation.timeline.v1" }"""));

        var entry = (await RunAsync()).Tests.ShouldHaveSingleItem();

        (entry.Test, entry.Status).ShouldBe(("Tests.A/Broken", OutputDiffStatus.Unread));
        entry.Note.ShouldBe("Tests.A/Broken/output.json cannot be read: output.json has the schema 42.ui-automation.timeline.v1, not 42.ui-automation.output.v1.");
    }

    [Theory]
    [InlineData("""{ "schema": "42.ui-automation.output.v1" }""", "output.json holds no test.")]
    [InlineData("""{ "schema": "42.ui-automation.output.v1", "test": { "id": "a/b/Run", "class": "Sample.Tests.SampleTests", "method": "Run", "displayName": "Run", "cases": [] } }""", "output.json holds no steps.")]
    public async Task RunAsync_MakesAHeadFileWithoutATestOrSteps_ANoteOfItsFolder(string json, string reason)
    {
        variables[OutputDiffReport.BaseVariable] = Previous;
        files.AddFile(files.Path.Combine(Artifacts, "Tests.A", "Partial", OutputModelFile.FileName), new MockFileData(json));
        Write(Previous, "Tests.A/Partial", Model("Partial", "1", "out"));

        var entry = (await RunAsync()).Tests.ShouldHaveSingleItem();

        (entry.Test, entry.Status, entry.Note).ShouldBe(("Tests.A/Partial", OutputDiffStatus.Unread, (string?)$"Tests.A/Partial/output.json cannot be read: {reason}"));
    }

    [Fact]
    public async Task RunAsync_MakesABaseFileThatCannotBeRead_ANoteOfTheTestOfItsFolder()
    {
        variables[OutputDiffReport.BaseVariable] = Previous;
        WriteHead("run-2/Tests.A/Broken/attempt-2", Model("Broken", "1", "out", attempt: 2));
        WriteHead("run-2/Tests.A/New", Model("New", "2", "out"));
        AddFile(Previous, "run-1/Tests.A/Broken", """{ "schema": "42.ui-automation.output.v1", "test": { "id": "x" } }""");
        AddFile(Previous, "run-1/Tests.A/Gone", "not JSON");

        var report = await RunAsync();

        report.Tests.Select(entry => (entry.Test, entry.Status, entry.Base)).ShouldBe(
        [
            ("SampleTests.Broken", OutputDiffStatus.Unread, "run-1/Tests.A/Broken"),
            ("SampleTests.New", OutputDiffStatus.New, null),
        ]);
        report.Tests[0].Note.ShouldBe("run-1/Tests.A/Broken/output.json cannot be read: output.json has a test without its id, class, method, display name or cases.");
        report.Tests[1].Note.ShouldBeNull();
    }

    [Fact]
    public async Task RunAsync_MakesABaseFileWithoutSteps_ANoteOfItsTest_InAFolderAndInTheRecordings()
    {
        const string withoutSteps = """{ "schema": "42.ui-automation.output.v1", "test": { "id": "a/b/Restore", "class": "Sample.Tests.SampleTests", "method": "Restore", "displayName": "Restore", "cases": [] } }""";
        WriteHead("Tests.A/Restore", Model("Restore", "489", "out"));
        AddFile(Previous, "Tests.A/Restore", withoutSteps);
        var set = Set("489", "aaaaaaa", new DateOnly(2026, 12, 14), Model("Restore", "489", "out"));
        source.Contents[set.Find(RecordingSetFiles.Output)!.Locator] = withoutSteps;
        source.Sets["489"] = [set];
        ancestry.Answers["aaaaaaa"] = CommitAncestry.Ancestor;

        var recordings = (await RunAsync()).Tests.ShouldHaveSingleItem();
        variables[OutputDiffReport.BaseVariable] = Previous;
        var folder = (await RunAsync()).Tests.ShouldHaveSingleItem();

        (recordings.Status, recordings.Base, recordings.Note).ShouldBe((OutputDiffStatus.Unread, set.BaseName, (string?)$"{set.BaseName}.output.json cannot be read: output.json holds no steps."));
        (folder.Status, folder.Base, folder.Note).ShouldBe((OutputDiffStatus.Unread, "Tests.A/Restore", (string?)"Tests.A/Restore/output.json cannot be read: output.json holds no steps."));
    }

    [Fact]
    public async Task RunAsync_MakesAFolderThatCannotBeWalked_ANote()
    {
        WriteHead("Tests.A/Restore", Model("Restore", "489", "out"));
        variables[OutputDiffReport.BaseVariable] = Previous;
        files.AddDirectory(Previous);
        var walked = new WalkFailing(files, Previous);

        var baseEntry = (await OutputDiffReport.RunAsync(walked.FileSystem, () => throw new InvalidOperationException("no case system"), new ThrowingAncestry(), Variable)).Tests.ShouldHaveSingleItem();
        variables.Remove(OutputDiffReport.BaseVariable);
        var headEntry = (await OutputDiffReport.RunAsync(new WalkFailing(files, Artifacts).FileSystem, () => CaseSystemOf(source), ancestry, Variable)).Tests.ShouldHaveSingleItem();

        (baseEntry.Test, baseEntry.Status, baseEntry.Note).ShouldBe(("SampleTests.Restore", OutputDiffStatus.Unread, (string?)$"the base folder {Previous} cannot be read: Access to a folder is denied."));
        (headEntry.Test, headEntry.Status, headEntry.Note).ShouldBe((".", OutputDiffStatus.Unread, (string?)$"{Artifacts} cannot be read: Access to a folder is denied."));
    }

    [Fact]
    public async Task RunAsync_TakesAnAncestor_BeforeANewerSetOfAnotherBranch()
    {
        WriteHead("Tests.A/Restore", Model("Restore", "489", "new"));
        var other = Set("489", "bbbbbbb", new DateOnly(2026, 12, 20), Model("Restore", "489", "other"));
        var main = Set("489", "aaaaaaa", new DateOnly(2026, 12, 14), Model("Restore", "489", "old"));
        source.Sets["489"] = [other, main];
        ancestry.Answers["bbbbbbb"] = CommitAncestry.NotAncestor;
        ancestry.Answers["aaaaaaa"] = CommitAncestry.Ancestor;

        var entry = (await RunAsync()).Tests.ShouldHaveSingleItem();

        (entry.Status, entry.Base, entry.Note, entry.Case).ShouldBe((OutputDiffStatus.Changed, main.BaseName, (string?)null, (string?)"489"));
        entry.Diff!.Changes.ShouldHaveSingleItem().Before.ShouldBe(["old"]);
        source.Opened.ShouldBe([main.Find(RecordingSetFiles.Output)!.Locator]);
        ancestry.Asked.ShouldBe([("bbbbbbb", HeadCommit), ("aaaaaaa", HeadCommit)]);
    }

    [Fact]
    public async Task RunAsync_AsksTheAncestryOfTheStartOfTheBranch_SoTheFirstRecordingOfThePullRequestIsNoBase()
    {
        variables[OutputDiffReport.SinceVariable] = Since;
        WriteHead("Tests.A/Restore", Model("Restore", "489", "second change"));
        var first = Set("489", "ccccccc", new DateOnly(2026, 12, 21), Model("Restore", "489", "first change"));
        var main = Set("489", "aaaaaaa", new DateOnly(2026, 12, 14), Model("Restore", "489", "old"));
        source.Sets["489"] = [first, main];
        ancestry.Answers["ccccccc"] = CommitAncestry.NotAncestor;
        ancestry.Answers["aaaaaaa"] = CommitAncestry.Ancestor;

        var entry = (await RunAsync()).Tests.ShouldHaveSingleItem();

        entry.Base.ShouldBe(main.BaseName);
        ancestry.Asked.ShouldAllBe(asked => asked.Head == Since);
    }

    [Fact]
    public async Task RunAsync_TakesASetOfUnknownAncestry_OnlyWithoutAKnownAncestor_WithItsNote()
    {
        WriteHead("Tests.A/Restore", Model("Restore", "489", "out"));
        var unknown = Set("489", "ddddddd", new DateOnly(2026, 12, 20), Model("Restore", "489", "out"));
        var notAncestor = Set("489", "eeeeeee", new DateOnly(2026, 12, 19), Model("Restore", "489", "out"));
        source.Sets["489"] = [unknown, notAncestor];
        ancestry.Answers["eeeeeee"] = CommitAncestry.NotAncestor;

        var entry = (await RunAsync()).Tests.ShouldHaveSingleItem();

        (entry.Status, entry.Base, entry.Note).ShouldBe((OutputDiffStatus.Same, unknown.BaseName, (string?)OutputDiffReport.UnknownAncestryNote));
    }

    [Fact]
    public async Task RunAsync_NotesANewerSetOfUnknownAncestry_ThatAKnownAncestorPassedOver()
    {
        WriteHead("Tests.A/Restore", Model("Restore", "489", "out"));
        var newest = Set("489", "ddddddd", new DateOnly(2026, 12, 20), Model("Restore", "489", "merged"));
        var other = Set("489", "bbbbbbb", new DateOnly(2026, 12, 19), Model("Restore", "489", "other"));
        var newer = Set("489", "eeeeeee", new DateOnly(2026, 12, 18), Model("Restore", "489", "merged"));
        var main = Set("489", "aaaaaaa", new DateOnly(2026, 12, 14), Model("Restore", "489", "out"));
        var older = Set("489", "fffffff", new DateOnly(2026, 12, 1), Model("Restore", "489", "merged"));
        ancestry.Answers["aaaaaaa"] = CommitAncestry.Ancestor;
        ancestry.Answers["bbbbbbb"] = CommitAncestry.NotAncestor;

        source.Sets["489"] = [newest, other, main, older];
        var one = (await RunAsync()).Tests.ShouldHaveSingleItem();
        source.Sets["489"] = [newest, newer, main, older];
        var two = (await RunAsync()).Tests.ShouldHaveSingleItem();
        source.Sets["489"] = [other, main, older];
        var none = (await RunAsync()).Tests.ShouldHaveSingleItem();

        (one.Status, one.Base).ShouldBe((OutputDiffStatus.Same, (string?)main.BaseName));
        one.Note.ShouldBe("the newer set case-489-20261220-ddddddd was passed over: its commit is not known to be on this branch's history");
        (two.Status, two.Base).ShouldBe((OutputDiffStatus.Same, (string?)main.BaseName));
        two.Note.ShouldBe("2 newer sets were passed over, the newest case-489-20261220-ddddddd: their commits are not known to be on this branch's history");
        (none.Base, none.Note).ShouldBe((main.BaseName, null));
        source.Opened.ShouldAllBe(locator => locator == main.Find(RecordingSetFiles.Output)!.Locator);
    }

    // The phone test is compared first and reads both models; the desktop test then knows that the newer set is of the
    // other layout, without a download of its own.
    [Fact]
    public async Task RunAsync_NotesNoSet_ThatIsKnownToBeOfAnotherLayout()
    {
        WriteHead("Tests.A/Restore-phone", Model("Restore", "489", "out", OutputModelFile.PhoneLayout));
        WriteHead("Tests.A/Restore-second", Model("Restore", "489", "out", OutputModelFile.DesktopLayout));
        var phone = Set("489", "ddddddd", new DateOnly(2026, 12, 20), Model("Restore", "489", "out", OutputModelFile.PhoneLayout));
        var desktop = Set("489", "aaaaaaa", new DateOnly(2026, 12, 14), Model("Restore", "489", "out", OutputModelFile.DesktopLayout));
        source.Sets["489"] = [phone, desktop];
        ancestry.Answers["aaaaaaa"] = CommitAncestry.Ancestor;

        var report = await RunAsync();

        report.Tests.Select(entry => (entry.Layout, entry.Base, entry.Note)).ShouldBe(
        [
            (OutputModelFile.DesktopLayout, desktop.BaseName, null),
            (OutputModelFile.PhoneLayout, phone.BaseName, OutputDiffReport.UnknownAncestryNote),
        ]);
        source.Opened.Count.ShouldBe(2);
    }

    [Fact]
    public async Task RunAsync_SkipsSets_OfAnotherVariant_Layout_OrCommit_AndWithoutAVideoOrAnOutputModel()
    {
        var test = TestData.Identity("Schema_Restore", new TestCaseLink("489", null)) with { Variant = "annotation" };
        WriteHead("Tests.A/Restore", DiffData.Model(test, [DiffData.Step(1, 1, "Run", ("v", DiffData.Value("new")))], OutputModelFile.DesktopLayout));
        var date = new DateOnly(2026, 12, 21);
        var otherVariant = Set("489", "aaaaaa1", date, Model("Schema_Restore", "489", "x"), variant: "type");
        var noVariant = Set("489", "aaaaaa2", date, Model("Schema_Restore", "489", "x"));
        var phone = Set("489", "aaaaaa3", date, DiffData.Model(test, [], OutputModelFile.PhoneLayout), variant: "annotation");
        var own = Set("489", HeadCommit[..7], date, Model("Schema_Restore", "489", "x"), variant: "annotation");
        var local = Set("489", "local", date, Model("Schema_Restore", "489", "x"), variant: "annotation");
        var withoutModel = Set("489", "aaaaaa4", date, null, variant: "annotation");
        var incomplete = Set("489", "aaaaaa5", date, Model("Schema_Restore", "489", "x"), variant: "annotation", complete: false);
        var basis = Set("489", "aaaaaa6", new DateOnly(2026, 12, 1), DiffData.Model(test, [DiffData.Step(1, 1, "Run", ("v", DiffData.Value("old")))], OutputModelFile.DesktopLayout), variant: "annotation");
        source.Sets["489"] = [otherVariant, noVariant, phone, own, local, withoutModel, incomplete, basis];
        foreach (var set in source.Sets["489"])
        {
            ancestry.Answers[set.Commit] = CommitAncestry.Ancestor;
        }

        var entry = (await RunAsync()).Tests.ShouldHaveSingleItem();

        (entry.Test, entry.Variant, entry.Layout, entry.Status, entry.Base).ShouldBe(("SampleTests.Schema_Restore", (string?)"annotation", (string?)"desktop", OutputDiffStatus.Changed, (string?)basis.BaseName));
        ancestry.Asked.Select(asked => asked.Commit).ShouldBe(["aaaaaa3", "aaaaaa6"]);
        source.Opened.Count.ShouldBe(2);
    }

    [Fact]
    public async Task RunAsync_IsNew_WithoutASet_AndWithANote_WhenNoSetIsABase()
    {
        WriteHead("Tests.A/First", Model("First", "1", "out"));
        WriteHead("Tests.A/Second", Model("Second", "2", "out"));
        source.Sets["2"] = [Set("2", "bbbbbbb", new DateOnly(2026, 12, 20), Model("Second", "2", "out"))];
        ancestry.Answers["bbbbbbb"] = CommitAncestry.NotAncestor;

        var report = await RunAsync();

        report.Tests.Select(entry => (entry.Test, entry.Status, entry.Note)).ShouldBe(
        [
            ("SampleTests.First", OutputDiffStatus.New, null),
            ("SampleTests.Second", OutputDiffStatus.New, OutputDiffReport.NoBaseNote),
        ]);
    }

    [Fact]
    public async Task RunAsync_ComparesEachCaseOfTheSystem_InItsCanonicalId()
    {
        WriteHead("Tests.A/Two", Model("Two", "  12 ", "out", cases: [new TestCaseLink("13", "Testiny"), new TestCaseLink("SCH-01", "Repository")]));
        WriteHead("Tests.A/Other", DiffData.Model(TestData.Identity("Other", new TestCaseLink("SCH-02", "Repository")), []));

        var report = await RunAsync();

        report.Tests.Select(entry => (entry.Test, entry.Case, entry.Status, entry.Note)).ShouldBe(
        [
            ("SampleTests.Other", null, OutputDiffStatus.New, "the test links no case of Testiny"),
            ("SampleTests.Two", "12", OutputDiffStatus.New, null),
            ("SampleTests.Two", "13", OutputDiffStatus.New, null),
        ]);
    }

    [Fact]
    public async Task RunAsync_MakesWhatCannotBeRead_ANoteOfItsTest()
    {
        WriteHead("Tests.A/Listed", Model("Listed", "1", "out"));
        WriteHead("Tests.A/Broken", Model("Broken", "2", "out"));
        source.Failing.Add("1");
        var broken = Set("2", "aaaaaaa", new DateOnly(2026, 12, 14), null);
        broken = broken with { Files = [.. broken.Files, new RecordingSetFile($"{broken.BaseName}.output.json", ".output.json", 1, "broken")] };
        source.Contents["broken"] = "not JSON";
        source.Sets["2"] = [broken];
        ancestry.Answers["aaaaaaa"] = CommitAncestry.Ancestor;

        var report = await RunAsync();

        report.Tests.Select(entry => (entry.Test, entry.Status, entry.Base)).ShouldBe(
        [
            ("SampleTests.Broken", OutputDiffStatus.Unread, broken.BaseName),
            ("SampleTests.Listed", OutputDiffStatus.Unread, null),
        ]);
        report.Tests[0].Note.ShouldStartWith($"{broken.BaseName}.output.json cannot be read: output.json is not valid JSON: ");
        report.Tests[1].Note.ShouldBe("the recordings of case 1 cannot be read: Testiny is down.");
    }

    [Fact]
    public async Task RunAsync_ComparesNoCase_WhenTheCaseSystemCannotBeMade()
    {
        WriteHead("Tests.A/Restore", Model("Restore", "489", "out", cases: [new TestCaseLink("490", null)]));

        var report = await OutputDiffReport.RunAsync(files, () => throw new UiAutomationSettingsException("Reporting:Testiny:ApiKey is not set."), ancestry, Variable);

        report.Tests.Select(entry => (entry.Case, entry.Status, entry.Note)).ShouldBe(
        [
            ("489", OutputDiffStatus.Unread, "Reporting:Testiny:ApiKey is not set."),
            ("490", OutputDiffStatus.Unread, "Reporting:Testiny:ApiKey is not set."),
        ]);
        files.File.Exists(files.Path.Combine(Root, OutputDiffReport.JsonFileName)).ShouldBeTrue();
    }

    private static OutputModelFile Model(
        string method,
        string caseId,
        string stdout,
        string? layout = null,
        int attempt = 1,
        TestOutcome outcome = TestOutcome.Passed,
        TestCaseLink[]? cases = null)
    {
        var test = TestData.Identity(method, [new TestCaseLink(caseId, null), .. cases ?? []]);
        return DiffData.Model(test, [DiffData.Step(1, 1, "Run", ("sform run", DiffData.Command(0, stdout)))], layout, attempt, outcome);
    }

    private static CaseSystem CaseSystemOf(ITestRecordingSource recordings)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Reporting:CaseSystem"] = "Testiny", ["Reporting:Testiny:ProjectId"] = "7" })
            .Build();
        var settings = new UiAutomationSettings(configuration, AppContext.BaseDirectory)
        {
            Reporting = configuration.GetSection("Reporting").Get<ReportingSettings>() ?? new ReportingSettings(),
        };

        return CaseSystem.Resolve(settings, new FakeSetup { TestManagementProviders = [new SourceProvider(recordings)] });
    }

    private Task<OutputDiffReport> RunAsync()
    {
        return OutputDiffReport.RunAsync(files, () => CaseSystemOf(source), ancestry, Variable);
    }

    private string? Variable(string name)
    {
        return variables.GetValueOrDefault(name);
    }

    private void WriteHead(string folder, OutputModelFile model)
    {
        Write(Artifacts, folder, model);
    }

    private void Write(string root, string folder, OutputModelFile model)
    {
        AddFile(root, folder, model.Write());
    }

    private void AddFile(string root, string folder, string content)
    {
        files.AddFile(files.Path.Combine([root, .. folder.Split('/'), OutputModelFile.FileName]), new MockFileData(content));
    }

    // A published set of the case with a video, and its output model when there is one.
    private RecordingSet Set(string caseId, string commit, DateOnly date, OutputModelFile? output, string? variant = null, bool complete = true)
    {
        var name = RecordingSetName.Create(caseId, new DateTimeOffset(date, TimeOnly.MinValue, TimeSpan.Zero), commit, variant);
        var set = new List<RecordingSetFile>();
        if (output is not null)
        {
            set.Add(new RecordingSetFile($"{name}.output.json", RecordingSetFiles.Output.Suffix, 1, $"{name}.output.json"));
            source.Contents[$"{name}.output.json"] = output.Write();
        }

        if (complete)
        {
            set.Add(new RecordingSetFile($"{name}.webm", RecordingSetFiles.Video.Suffix, 1, $"{name}.webm"));
        }

        return new RecordingSet("Testiny", caseId, name, date, RecordingSetName.ShortCommit(commit), set, complete, variant);
    }

    // The ancestry of each commit by Answers, Unknown for any other; every ask is kept.
    private sealed class FakeAncestry : ICommitAncestry
    {
        public Dictionary<string, CommitAncestry> Answers { get; } = [];

        public List<(string Commit, string Head)> Asked { get; } = [];

        public CommitAncestry Of(string commit, string head)
        {
            Asked.Add((commit, head));
            return Answers.GetValueOrDefault(commit, CommitAncestry.Unknown);
        }
    }

    // The mock file system, whose walk of one folder fails on its first step, as the walk of a folder with a subfolder
    // without access does.
    private sealed class WalkFailing
    {
        public WalkFailing(MockFileSystem files, string failing)
        {
            var directory = new Mock<IDirectory>();
            directory.Setup(d => d.Exists(It.IsAny<string?>())).Returns((string? path) => files.Directory.Exists(path));
            directory.Setup(d => d.CreateDirectory(It.IsAny<string>())).Returns((string path) => files.Directory.CreateDirectory(path));
            directory.Setup(d => d.EnumerateFiles(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<SearchOption>()))
                .Returns((string path, string pattern, SearchOption option) => string.Equals(path, files.Path.GetFullPath(failing), StringComparison.Ordinal)
                    ? Denied()
                    : files.Directory.EnumerateFiles(path, pattern, option));

            var fileSystem = new Mock<IFileSystem>();
            fileSystem.Setup(f => f.Directory).Returns(directory.Object);
            fileSystem.Setup(f => f.File).Returns(files.File);
            fileSystem.Setup(f => f.Path).Returns(files.Path);
            FileSystem = fileSystem.Object;
        }

        public IFileSystem FileSystem { get; }

        private static IEnumerable<string> Denied()
        {
            yield return "never seen";
            throw new UnauthorizedAccessException("Access to a folder is denied.");
        }
    }

    private sealed class ThrowingAncestry : ICommitAncestry
    {
        public CommitAncestry Of(string commit, string head)
        {
            throw new InvalidOperationException("The folder mode asks no git.");
        }
    }

    // Sets in memory by case; a case of Failing throws when listed, and each file opened is kept.
    private sealed class MemorySource : ITestRecordingSource
    {
        public string System => "Testiny";

        public Dictionary<string, IReadOnlyList<RecordingSet>> Sets { get; } = [];

        public Dictionary<string, string> Contents { get; } = [];

        public HashSet<string> Failing { get; } = [];

        public List<string> Opened { get; } = [];

        public Task<IReadOnlyList<RecordingSet>> ListAsync(string caseId, CancellationToken cancellationToken = default)
        {
            if (Failing.Contains(caseId))
            {
                throw new HttpRequestException("Testiny is down.");
            }

            return Task.FromResult(Sets.TryGetValue(caseId, out var sets) ? sets : (IReadOnlyList<RecordingSet>)[]);
        }

        public Task<Stream> OpenAsync(RecordingSetFile file, CancellationToken cancellationToken = default)
        {
            Opened.Add(file.Locator);
            return Task.FromResult<Stream>(new MemoryStream(Encoding.UTF8.GetBytes(Contents[file.Locator])));
        }
    }

    private sealed class SourceProvider(ITestRecordingSource recordings) : ITestRecordingSourceProvider
    {
        public string System => "Testiny";

        public ITestRecordingSource CreateRecordingSource(IServiceProvider services, IConfiguration section)
        {
            return recordings;
        }
    }
}
