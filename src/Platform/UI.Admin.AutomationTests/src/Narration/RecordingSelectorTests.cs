using System.IO.Abstractions.TestingHelpers;

namespace _42.Platform.UI.Admin.AutomationTests.Narration;

// The selector of a recording run on a repository in memory, with git answered by the test.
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
        var before = TestNarration.Parse("Annotations/SampleTests.cs", OldTests).Single(test => test.Method == "Unchanged");
        var after = TestNarration.Parse("Annotations/SampleTests.cs", NewTests).Single(test => test.Method == "Unchanged");

        await Assert.That(after.SourceHash).IsEqualTo(before.SourceHash);
        await Assert.That(after.SourceHash).StartsWith("sha256:");
    }

    private RecordingSelector Selector()
    {
        return new RecordingSelector(files, Repository, arguments =>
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
