using System.IO.Abstractions.TestingHelpers;
using _42.Testing.UI.Automation.Reporting.Testiny;
using _42.Testing.UI.Automation.Runtime.Scenarios;

namespace _42.Platform.UI.Admin.AutomationTests.Narration;

// The selector of a recording run on a repository in memory, with git answered by the test, and the case ids of the
// suite's case system, Testiny.
[Category(PlatformCategories.Narration)]
public sealed class RecordingSelectorTests
{
    private const string Repository = "/repo";
    private const string Project = RecordingSelector.ProjectFolder;

    private const string OldTests = """
        public sealed class SampleTests : PlatformTest
        {
            [Test]
            [TestCase(1)]
            public async Task Changed()
            {
                await Open();
            }

            [Test]
            [TestCase(2)]
            public async Task Unchanged()
            {
                // A comment and the layout do not count.
                await Open();
            }

            [Test]
            public async Task Maintenance()
            {
                await Open();
            }
        }
        """;

    private const string NewTests = """
        public sealed class SampleTests : PlatformTest
        {
            [Test]
            [TestCase(1)]
            public async Task Changed()
            {
                await Open();
                await Close();
            }

            [Test]
            [TestCase(2)]
            public async Task Unchanged()
            {
                // The comment changed.
                await   Open();
            }

            [Test]
            [TestCase(3)]
            [PhoneOnly]
            public async Task Added()
            {
                await Open();
            }

            [Test]
            public async Task Maintenance()
            {
                await Close();
            }
        }
        """;

    private const string OtherTests = """
        public sealed class OtherTests : PlatformTest
        {
            [Test]
            [TestCase(4)]
            public async Task UsesTheFilter()
            {
                await page.FilterCount.ClickAsync();
            }

            [Test]
            [TestCase(5)]
            public async Task UsesNothingChanged()
            {
                await page.Title.ClickAsync();
            }
        }
        """;

    private const string OldPage = """
        public sealed class SamplePage
        {
            public ILocator FilterCount => app.Page.Locator("span");

            public ILocator Title => app.Page.Locator("h1");
        }
        """;

    private const string NewPage = """
        public sealed class SamplePage
        {
            public ILocator FilterCount => app.Page.Locator("span").Describe("the filter's count");

            public ILocator Title => app.Page.Locator("h1");
        }
        """;

    // A new check of the sources with a member of the same name as a page object's: not one the tests use.
    private const string NewCheck = """
        public static class SampleCheck
        {
            public static string Title(string file) => file;
        }
        """;

    // A step of the shared Platform library and a test of the suite that calls it.
    private const string SharedPath = "src/Platform/Automation.Shared/src/Access/SharedSteps.cs";

    private const string OldShared = """
        public static class SharedSteps
        {
            public static Task SignInAsync(string email) => Task.CompletedTask;

            public static Task SignOutAsync() => Task.CompletedTask;
        }
        """;

    private const string NewShared = """
        public static class SharedSteps
        {
            public static Task SignInAsync(string email) => Task.Delay(1);

            public static Task SignOutAsync() => Task.CompletedTask;
        }
        """;

    private const string SignInTests = """
        public sealed class SignInTests : PlatformTest
        {
            [Test]
            [TestCase(6)]
            public async Task SignsIn()
            {
                await SharedSteps.SignInAsync("reader@example.com");
            }
        }
        """;

    // Two test classes of one name in two folders and namespaces: their tests share a name.
    private const string AnnotationListTests = """
        namespace Annotations;

        public sealed class ListTests : PlatformTest
        {
            [Test]
            [TestCase(7)]
            public async Task Lists()
            {
                await page.FilterCount.ClickAsync();
            }
        }
        """;

    private const string GraphListTests = """
        namespace Graph;

        public sealed class ListTests : PlatformTest
        {
            [Test]
            [TestCase(8)]
            public async Task Lists()
            {
                await page.Title.ClickAsync();
            }
        }
        """;

    // A class whose test takes its variants from JSON models (ModelTests.json next to it), and its helper.
    private const string ModelTestsPath = $"{Project}/Tests/Configurations/ModelTests.cs";

    private const string ModelsPath = $"{Project}/Tests/Configurations/ModelTests.json";

    private const string ModelTests = """
        public sealed class ModelTests : PlatformTest
        {
            public static IEnumerable<TestDataRow<RestoreModel>> Kinds() => JsonModels.Read<RestoreModel>(typeof(ModelTests), nameof(Restore));

            [Test]
            [MethodDataSource(nameof(Kinds))]
            public async Task Restore(RestoreModel model)
            {
                await Step(1, "Open");
                await Prepare();
            }

            private static Task Prepare() => Task.CompletedTask;
        }

        public sealed record RestoreModel(string Kind, int Count);
        """;

    private const string Models = """
        {
          "Restore": [
            { "$name": "type", "$case": 21, "kind": "type", "count": 1 },
            { "$name": "annotation", "$case": 22, "kind": "annotation", "count": 1 },
          ],
        }
        """;

    private readonly MockFileSystem files = new();
    private readonly List<string> calls = [];

    // What the fake git answers: the files that differ from the merge base "base" (diff and ls-files), and their texts
    // at the base (none for a new file).
    private readonly List<string> diffed = [$"{Project}/Tests/Annotations/SampleTests.cs", $"{Project}/Pages/SamplePage.cs", $"{Project}/testsettings.recording.json"];
    private readonly List<string> untracked = [$"{Project}/Checks/SampleCheck.cs"];
    private readonly Dictionary<string, string> previous = new(StringComparer.Ordinal)
    {
        [$"{Project}/Tests/Annotations/SampleTests.cs"] = OldTests,
        [$"{Project}/Pages/SamplePage.cs"] = OldPage,
    };

    public RecordingSelectorTests()
    {
        files.AddFile($"{Repository}/{Project}/Tests/Annotations/SampleTests.cs", new MockFileData(NewTests));
        files.AddFile($"{Repository}/{Project}/Tests/Graph/OtherTests.cs", new MockFileData(OtherTests));
        files.AddFile($"{Repository}/{Project}/Pages/SamplePage.cs", new MockFileData(NewPage));
        files.AddFile($"{Repository}/{Project}/Checks/SampleCheck.cs", new MockFileData(NewCheck));
    }

    [Test]
    public async Task Changed_TakesChangedAndNewTests_AndTheTestsOfAChangedMember_NotOfACheck()
    {
        var changed = Selector().Changed("origin/main");
        var selected = changed.Tests;

        await Assert.That(selected.Select(item => $"{item.Test.Name}: {item.Reason}")).IsEquivalentTo(
        [
            "SampleTests.Added: new test",
            "SampleTests.Changed: test changed",
            "OtherTests.UsesTheFilter: uses SamplePage.FilterCount",
        ]);
        await Assert.That(selected.Single(item => item.Test.Method == "Added").Test.Phone).IsTrue();
        await Assert.That(selected.Select(item => item.Direct)).IsEquivalentTo([true, true, false]);
        await Assert.That(selected.Single(item => item.Test.Method == "UsesTheFilter").Members).IsEquivalentTo(["SamplePage.FilterCount"]);
        await Assert.That(changed.Unused).IsEmpty();
        await Assert.That(calls[0]).IsEqualTo("merge-base origin/main HEAD");
        await Assert.That(calls[1]).IsEqualTo($"diff --name-only base --no-renames -- {string.Join(' ', RecordingSelector.SourceFolders)}");
    }

    // A step of Automation.Shared reaches the tests that call it, which are taken as tests that use changed code.
    [Test]
    public async Task Changed_TakesTheTestsOfAChangedSharedStep_AsShared()
    {
        files.AddFile($"{Repository}/{SharedPath}", new MockFileData(NewShared));
        files.AddFile($"{Repository}/{Project}/Tests/Access/SignInTests.cs", new MockFileData(SignInTests));
        Only((SharedPath, OldShared));

        var changed = Selector().Changed("origin/main");

        await Assert.That(changed.Tests.Select(item => $"{item.Test.Name}: {item.Reason}")).IsEquivalentTo(["SignInTests.SignsIn: uses SharedSteps.SignInAsync"]);
        await Assert.That(changed.Tests.Single().Direct).IsFalse();
        await Assert.That(changed.Tests.Single().Members).IsEquivalentTo(["SharedSteps.SignInAsync"]);
    }

    // A helper and the header of a test class are the test's own: its tests are direct.
    [Test]
    public async Task Changed_TakesTheTestsOfAChangedHelperOrHeader_AsDirect()
    {
        files.AddFile($"{Repository}/{ModelTestsPath}", new MockFileData(ModelTests.Replace("private static Task Prepare() => Task.CompletedTask;", "private static Task Prepare() => Task.Delay(1);", StringComparison.Ordinal)));
        files.AddFile($"{Repository}/{ModelsPath}", new MockFileData(Models));
        Only((ModelTestsPath, ModelTests), (ModelsPath, Models));

        var helper = Selector().Changed("origin/main").Tests;

        files.AddFile($"{Repository}/{ModelTestsPath}", new MockFileData(ModelTests.Replace("ModelTests : PlatformTest", "ModelTests : PlatformTest, IDisposable", StringComparison.Ordinal)));
        var header = Selector().Changed("origin/main").Tests;

        await Assert.That(helper.Select(item => $"{item.Test.Name}: {item.Reason}: {item.Direct}")).IsEquivalentTo(
        [
            "ModelTests.Restore(annotation): uses ModelTests.Prepare: True",
            "ModelTests.Restore(type): uses ModelTests.Prepare: True",
        ]);
        await Assert.That(header.Select(item => $"{item.Test.Name}: {item.Reason}: {item.Direct}")).IsEquivalentTo(
        [
            "ModelTests.Restore(annotation): uses ModelTests: True",
            "ModelTests.Restore(type): uses ModelTests: True",
        ]);
    }

    // Two test classes of one name share their tests' name, as their declarations share a key: a change that one of them
    // reaches takes both, and a change of one class takes its own test alone.
    [Test]
    public async Task Changed_WithTwoTestClassesOfOneName_ComparesEachTestWithTheOldTestsOfItsName()
    {
        const string annotationsPath = $"{Project}/Tests/Annotations/ListTests.cs";
        const string graphPath = $"{Project}/Tests/Graph/ListTests.cs";
        files.AddFile($"{Repository}/{annotationsPath}", new MockFileData(AnnotationListTests));
        files.AddFile($"{Repository}/{graphPath}", new MockFileData(GraphListTests));
        Only(($"{Project}/Pages/SamplePage.cs", OldPage));

        var ofThePage = Selector().Changed("origin/main").Tests;

        files.AddFile($"{Repository}/{graphPath}", new MockFileData(GraphListTests.Replace("await page.Title.ClickAsync();", "await page.Title.ClickAsync();\n        await Close();", StringComparison.Ordinal)));
        Only((graphPath, GraphListTests));
        var ofTheClass = Selector().Changed("origin/main").Tests;

        await Assert.That(ofThePage.Select(Described)).IsEquivalentTo(
        [
            "ListTests.Lists (7): uses SamplePage.FilterCount",
            "ListTests.Lists (8): uses SamplePage.FilterCount",
            "OtherTests.UsesTheFilter (4): uses SamplePage.FilterCount",
        ]);
        await Assert.That(ofTheClass.Select(Described)).IsEquivalentTo(["ListTests.Lists (8): test changed"]);

        static string Described(RecordingSelector.SelectedTest item) => $"{item.Test.Name} ({string.Join(", ", item.Test.Cases)}): {item.Reason}";
    }

    // A page object that moves into the shared project (another folder, namespace and access, partial) changes no
    // declaration.
    [Test]
    public async Task Changed_OfAFileThatMovesToAnotherSourceFolder_SelectsNothing()
    {
        const string movedPath = "src/Platform/Automation.Shared/src/Pages/SamplePage.cs";
        var internalPage = OldPage.Replace("public sealed class", "internal sealed class", StringComparison.Ordinal);
        var moved = $"namespace _42.Platform.Automation.Shared.Pages;\n\n{OldPage.Replace("public sealed class", "public sealed partial class", StringComparison.Ordinal)}";
        files.RemoveFile($"{Repository}/{Project}/Pages/SamplePage.cs");
        files.AddFile($"{Repository}/{movedPath}", new MockFileData(moved));
        Only(($"{Project}/Pages/SamplePage.cs", internalPage), (movedPath, null));

        var changed = Selector().Changed("origin/main");

        await Assert.That(changed.Tests).IsEmpty();
        await Assert.That(changed.Unused).IsEmpty();
    }

    // A changed declaration that no test with a case reaches, and a removed one, are Unused and select nothing.
    [Test]
    public async Task Changed_OfCodeThatNoTestReaches_IsUnused()
    {
        files.AddFile($"{Repository}/{Project}/Pages/SamplePage.cs", new MockFileData(OldPage.Replace("public ILocator Title => app.Page.Locator(\"h1\");", "public ILocator Spare => app.Page.Locator(\"h2\");", StringComparison.Ordinal)));
        Only(($"{Project}/Pages/SamplePage.cs", OldPage));

        var changed = Selector().Changed("origin/main");

        await Assert.That(changed.Tests).IsEmpty();
        await Assert.That(changed.Unused).IsEquivalentTo(["SamplePage.Spare", "SamplePage.Title"]);
    }

    // Models that are added give new variants; an edited model or $case changes its variant alone; reordered keys and a
    // comment change nothing; removed models leave nothing to record.
    [Test]
    public async Task Changed_FollowsTheModels()
    {
        files.AddFile($"{Repository}/{ModelTestsPath}", new MockFileData(ModelTests));

        await Assert.That(Reasons(Models, null)).IsEquivalentTo(["ModelTests.Restore(annotation): new variant", "ModelTests.Restore(type): new variant"]);
        await Assert.That(Reasons(Models.Replace("\"kind\": \"type\", \"count\": 1", "\"kind\": \"type\", \"count\": 2", StringComparison.Ordinal), Models)).IsEquivalentTo(["ModelTests.Restore(type): model changed"]);
        await Assert.That(Reasons(Models.Replace("\"$case\": 22", "\"$case\": 23", StringComparison.Ordinal), Models)).IsEquivalentTo(["ModelTests.Restore(annotation): model changed"]);
        await Assert.That(Reasons(Models.Replace("\"kind\": \"type\", \"count\": 1", "\"count\": 1, \"kind\": \"type\"", StringComparison.Ordinal).Replace("\"Restore\": [", "// Reordered.\n  \"Restore\": [", StringComparison.Ordinal), Models)).IsEmpty();
        await Assert.That(Reasons(null, Models)).IsEmpty();
    }

    // A skipped variant is no recording; one that loses its $skip is new, and one that gets a new name is too.
    [Test]
    public async Task Changed_LeavesOutSkippedVariants_AndTakesOneThatLosesItsSkip()
    {
        var skipped = Models.Replace("\"$name\": \"annotation\",", "\"$name\": \"annotation\", \"$skip\": \"not yet\",", StringComparison.Ordinal);
        files.AddFile($"{Repository}/{ModelTestsPath}", new MockFileData(ModelTests));

        await Assert.That(Reasons(skipped, null)).IsEquivalentTo(["ModelTests.Restore(type): new variant"]);
        await Assert.That(Reasons(Models, skipped)).IsEquivalentTo(["ModelTests.Restore(annotation): new variant"]);
        await Assert.That(Reasons(skipped, Models)).IsEmpty();
        await Assert.That(Selector().Tests().Select(test => test.Name)).Contains("ModelTests.Restore(type)").And.DoesNotContain("ModelTests.Restore(annotation)");
        await Assert.That(Reasons(Models.Replace("\"$name\": \"annotation\"", "\"$name\": \"descendant\"", StringComparison.Ordinal), Models)).IsEquivalentTo(["ModelTests.Restore(descendant): new variant"]);
    }

    // A model file that does not parse stops the selection with its problems; in the old state it counts as absent.
    [Test]
    public async Task Changed_WithModelsThatDoNotParse_StopsNowAndTakesThemAsNewBefore()
    {
        files.AddFile($"{Repository}/{ModelTestsPath}", new MockFileData(ModelTests));

        await Assert.That(Reasons(Models, "{ \"Restore\": [] }")).IsEquivalentTo(["ModelTests.Restore(annotation): new variant", "ModelTests.Restore(type): new variant"]);
        var exception = Assert.Throws<ScenarioModelException>(() => Reasons("{ \"Restore\": [] }", Models));
        await Assert.That(exception.Problems.Single()).IsEqualTo("ModelTests.json: Restore: the array of variants is empty.");
    }

    // ChangedSince: the declarations that differ between a commit and the working tree, kept per commit; null for a
    // commit git does not know.
    [Test]
    public async Task ChangedSince_GivesTheChangedDeclarations_OrNullForAnUnknownCommit()
    {
        var selector = Selector();

        await Assert.That(selector.ChangedSince("base")).IsEquivalentTo(["SamplePage.FilterCount", "SampleTests.Added", "SampleTests.Changed", "SampleTests.Maintenance"]);
        await Assert.That(selector.ChangedSince("base")).IsEquivalentTo(["SamplePage.FilterCount", "SampleTests.Added", "SampleTests.Changed", "SampleTests.Maintenance"]);
        await Assert.That(selector.ChangedSince("1a2b3c4")).IsNull();
        await Assert.That(calls.Count(call => call.StartsWith("rev-parse --verify --quiet base", StringComparison.Ordinal))).IsEqualTo(1);
        await Assert.That(calls.Count(call => call.StartsWith("diff --name-only base", StringComparison.Ordinal))).IsEqualTo(1);
    }

    [Test]
    public async Task AllCasesAndArea_SelectByTheSourceAsItIs_AndOnlyTestsWithACase()
    {
        await Assert.That(Selector().All().Count).IsEqualTo(5);
        await Assert.That(Selector().Cases(["2", "4"]).Select(item => item.Test.Name)).IsEquivalentTo(["SampleTests.Unchanged", "OtherTests.UsesTheFilter"]);
        await Assert.That(Selector().Area("graph").Select(item => item.Test.Name)).IsEquivalentTo(["OtherTests.UsesTheFilter", "OtherTests.UsesNothingChanged"]);
    }

    [Test]
    public async Task TheSourceHash_IgnoresCommentsAndLayout()
    {
        var before = TestNarration.Parse("Annotations/SampleTests.cs", OldTests, TestinyReporterProvider.Instance.NormalizeCaseId).Single(test => test.Method == "Unchanged");
        var after = TestNarration.Parse("Annotations/SampleTests.cs", NewTests, TestinyReporterProvider.Instance.NormalizeCaseId).Single(test => test.Method == "Unchanged");

        await Assert.That(after.SourceHash).IsEqualTo(before.SourceHash);
        await Assert.That(after.SourceHash).StartsWith("sha256:");
    }

    [Test]
    public async Task Cases_TakeIdsOfTheCaseSystem_InAnyFormItReads()
    {
        files.AddFile($"{Repository}/{Project}/Tests/Graph/ReferenceTests.cs", new MockFileData("""
            public sealed class ReferenceTests : PlatformTest
            {
                [Test]
                [TestCase("GRA-REF-01")]
                public async Task Referenced() { }
            }
            """));

        await Assert.That(Selector().Cases(["TC-2", " tc_4 "]).Select(item => item.Test.Name)).IsEquivalentTo(["SampleTests.Unchanged", "OtherTests.UsesTheFilter"]);
        await Assert.That(Selector().Cases(["TC-0002"]).Select(item => item.Test.Name)).IsEquivalentTo(["SampleTests.Unchanged"]);

        // An id Testiny does not read is taken as it is written, as the test's link is.
        await Assert.That(Selector().Cases(["GRA-REF-01"]).Select(item => item.Test.Name)).IsEquivalentTo(["ReferenceTests.Referenced"]);
        await Assert.That(Selector().Cases([string.Empty, "TC-99"])).IsEmpty();
    }

    // With the case ids of a case system whose cases are at hand (CaseSystem.CanonicalCaseId of repository mode), a test
    // that links an alias has the case's id, and Cases takes the case's id or the alias.
    [Test]
    public async Task Cases_TakeTheReferenceOrTheAlias_OfACaseThatATestLinksByItsAlias()
    {
        files.AddFile($"{Repository}/{Project}/Tests/Graph/AliasTests.cs", new MockFileData("""
            public sealed class AliasTests : PlatformTest
            {
                [Test]
                [TestCase(491)]
                public async Task Aliased() { }
            }
            """));
        var aliases = new Dictionary<string, string>(StringComparer.Ordinal) { ["491"] = "SCH-TYP-06", ["SCH-TYP-06"] = "SCH-TYP-06" };

        var selector = Selector(id => aliases.GetValueOrDefault(id.Trim()) ?? id.Trim());

        await Assert.That(selector.Cases(["SCH-TYP-06"]).Select(item => item.Test.Name)).IsEquivalentTo(["AliasTests.Aliased"]);
        await Assert.That(selector.Cases([" 491 "]).Select(item => item.Test.Name)).IsEquivalentTo(["AliasTests.Aliased"]);
        await Assert.That(selector.Area("graph").Single(item => item.Test.Name == "AliasTests.Aliased").Test.Cases).IsEquivalentTo(["SCH-TYP-06"]);
    }

    // The reasons of Changed with the models now and at the base (null: no file), the class ModelTests unchanged.
    private IReadOnlyList<string> Reasons(string? now, string? before)
    {
        if (now is null)
        {
            if (files.FileExists($"{Repository}/{ModelsPath}"))
            {
                files.RemoveFile($"{Repository}/{ModelsPath}");
            }
        }
        else
        {
            files.AddFile($"{Repository}/{ModelsPath}", new MockFileData(now));
        }

        Only((ModelsPath, before));
        return [.. Selector().Changed("origin/main").Tests.Select(item => $"{item.Test.Name}: {item.Reason}").Order(StringComparer.Ordinal)];
    }

    // The files that differ from the base, with their texts there (null: a new file); no other file differs.
    private void Only(params (string Path, string? Before)[] changes)
    {
        diffed.Clear();
        untracked.Clear();
        previous.Clear();
        foreach (var (path, before) in changes)
        {
            diffed.Add(path);
            if (before is not null)
            {
                previous[path] = before;
            }
        }
    }

    private RecordingSelector Selector(Func<string, string?>? normalizeCaseId = null)
    {
        return new RecordingSelector(files, Repository, normalizeCaseId ?? TestinyReporterProvider.Instance.NormalizeCaseId, arguments =>
        {
            var call = string.Join(' ', arguments);
            calls.Add(call);
            return call switch
            {
                "merge-base origin/main HEAD" => "base\n",
                "rev-parse --verify --quiet base^{commit}" => "base\n",
                _ when call.StartsWith("rev-parse", StringComparison.Ordinal) => throw new InvalidOperationException($"git {call} failed (1): "),
                _ when call.StartsWith("diff --name-only base", StringComparison.Ordinal) => string.Join('\n', diffed) + "\n",
                _ when call.StartsWith("ls-files", StringComparison.Ordinal) => string.Join('\n', untracked) + "\n",
                _ when call.StartsWith("show base:", StringComparison.Ordinal) => previous.TryGetValue(call["show base:".Length..], out var text)
                    ? text
                    : throw new InvalidOperationException($"git {call} failed (128): fatal: path exists on disk, but not in 'base'"),
                _ => throw new InvalidOperationException($"git {call} is not expected."),
            };
        });
    }
}
