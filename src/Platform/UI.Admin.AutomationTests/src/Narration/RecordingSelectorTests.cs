using System.IO.Abstractions.TestingHelpers;
using _42.Testing.UI.Automation.Reporting.Testiny;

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

    private readonly MockFileSystem files = new();
    private readonly List<string> calls = [];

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
        var selected = Selector().Changed("origin/main");

        await Assert.That(selected.Select(item => $"{item.Test.Name}: {item.Reason}")).IsEquivalentTo(
        [
            "SampleTests.Added: new test",
            "SampleTests.Changed: test changed",
            "OtherTests.UsesTheFilter: uses FilterCount",
        ]);
        await Assert.That(selected.Single(item => item.Test.Method == "Added").Test.Phone).IsTrue();
        await Assert.That(calls[0]).IsEqualTo("merge-base origin/main HEAD");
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

    private RecordingSelector Selector(Func<string, string?>? normalizeCaseId = null)
    {
        return new RecordingSelector(files, Repository, normalizeCaseId ?? TestinyReporterProvider.Instance.NormalizeCaseId, arguments =>
        {
            var call = string.Join(' ', arguments);
            calls.Add(call);
            return call switch
            {
                "merge-base origin/main HEAD" => "base\n",
                _ when call.StartsWith("diff --name-only base", StringComparison.Ordinal) => $"{Project}/Tests/Annotations/SampleTests.cs\n{Project}/Pages/SamplePage.cs\n{Project}/testsettings.recording.json\n",
                _ when call.StartsWith("ls-files", StringComparison.Ordinal) => $"{Project}/Checks/SampleCheck.cs\n",
                $"show base:{Project}/Tests/Annotations/SampleTests.cs" => OldTests,
                $"show base:{Project}/Pages/SamplePage.cs" => OldPage,
                _ => throw new InvalidOperationException($"git {call} is not expected."),
            };
        });
    }
}
