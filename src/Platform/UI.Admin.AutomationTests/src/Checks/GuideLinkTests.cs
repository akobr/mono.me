using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;
using _42.Testing.UI.Automation.Runtime.TUnit;

namespace _42.Platform.UI.Admin.AutomationTests.Checks;

// The links of the guide (docs/Libraries/Testing/UI.Automation/guide/) resolve (GuideLinks): a renamed page or heading
// fails here instead of leaving a dead link in the guide. Plain TUnit tests, no target; the check of the guide is skipped
// when the test assembly runs outside the repository (the guide is not at hand), its self tests run on a MockFileSystem.
[Category(PlatformCategories.Checks)]
[Unreported]
public sealed class GuideLinkTests
{
    private const string Repository = "/repo";

    private const string Chapter = "guide/01-sample.md";

    private const string Hint = " (a heading's anchor is its text in lowercase, without punctuation, with '-' for each space)";

    private const string Reference = """
        # The reference

        ## The setup of a project: `IUiAutomationSetup`

        ## Tests without a browser (`AutomationTest`)

        ## Steps

        ## Steps

        ### The fake editor (mode E)

        <a id="an-old-name"></a>

        ```markdown
        ## A heading in a fence
        ```
        """;

    [Test]
    public async Task TheGuidesLinks_Resolve()
    {
        if (GuideLinks.CheckRepository(new FileSystem()) is not { } report)
        {
            Skip.Test("The test assembly runs outside the repository, so the guide is not at hand.");
            throw new InvalidOperationException("Unreachable.");
        }

        Console.WriteLine($"The guide ({GuideExcerpts.GuideFolder}): {report.Chapters} chapters, {report.Links} relative links.");
        var problems = report.Problems.Select(problem => problem.ToString()).ToList();
        await Assert.That(problems).IsEmpty().Because(
            $"every relative link of the guide names a file of the repository, and its #anchor a heading of that page; fix the link, or the heading it names:{Environment.NewLine}  {string.Join($"{Environment.NewLine}  ", problems)}");
    }

    [Test]
    public async Task ALink_ToAPage_ItsHeadings_AndItsHtmlAnchors_Resolves()
    {
        const string markdown = """
            # A chapter

            ## Try it

            The [reference](../docs/readme.md), its [setup](../docs/readme.md#the-setup-of-a-project-iuiautomationsetup), a
            [test without a browser](../docs/readme.md#tests-without-a-browser-automationtest), both [steps](../docs/readme.md#steps)
            and [again](../docs/readme.md#steps-1), [the editor](../docs/readme.md#the-fake-editor-mode-e "a title") and an
            [old name](../docs/readme.md#an-old-name).

            A [spec](../docs/specs/2026-12-19%20A%20Spec.md), a [folder](../docs/specs/), a [script](../src/Run%20It.ps1),
            [this page's section](#try-it), an ![image](images/run.png) and [a site](https://42for.net/tools/) are links.

            [the reference]: ../docs/readme.md#steps
            """;

        var report = GuideLinks.CheckChapter(Sources(), Repository, Chapter, markdown);

        await Assert.That(Problems(report)).IsEmpty();
        await Assert.That(report.Links).IsEqualTo(13);
    }

    [Test]
    public async Task ALink_DecodesTheFileNameAndAnchorSeparately()
    {
        var fileSystem = Sources();
        fileSystem.AddFile("/repo/docs/Guide #2.md", new MockFileData("## Résumé"));

        var report = GuideLinks.CheckChapter(fileSystem, Repository, Chapter, """
            [Working link](../docs/Guide%20%232.md#r%C3%A9sum%C3%A9)
            [Missing anchor](../docs/Guide%20%232.md#r%C3%A9sum%C3%A9-2)
            """);

        await Assert.That(report.Links).IsEqualTo(2);
        await Assert.That(Problems(report)).IsEquivalentTo(
        [
            $"{Chapter}:2: ../docs/Guide%20%232.md#r%C3%A9sum%C3%A9-2: docs/Guide #2.md has no heading #résumé-2{Hint}",
        ]);
    }

    [Test]
    public async Task ABrokenLink_FailsWithTheChapterAndTheLine()
    {
        const string markdown = """
            # A chapter

            A [missing page](../docs/missing.md) and a [missing heading](../docs/readme.md#settings).
            A heading [in a fence](../docs/readme.md#a-heading-in-a-fence), an [anchor into a script](../src/Run%20It.ps1#top),
            a [section of this page](#what-you-will-learn) and a [page outside](../../outside.md).
            """;

        var report = GuideLinks.CheckChapter(Sources(), Repository, Chapter, markdown);

        await Assert.That(Problems(report)).IsEquivalentTo(
        [
            $"{Chapter}:3: ../docs/missing.md: docs/missing.md does not exist",
            $"{Chapter}:3: ../docs/readme.md#settings: docs/readme.md has no heading #settings{Hint}",
            $"{Chapter}:4: ../docs/readme.md#a-heading-in-a-fence: docs/readme.md has no heading #a-heading-in-a-fence{Hint}",
            $"{Chapter}:4: ../src/Run%20It.ps1#top: an anchor into src/Run It.ps1, which is not a markdown page",
            $"{Chapter}:5: #what-you-will-learn: the chapter has no heading #what-you-will-learn{Hint}",
            $"{Chapter}:5: ../../outside.md: ../../outside.md is outside the repository",
        ]);
    }

    [Test]
    public async Task ALink_InAFenceOrInCode_IsText()
    {
        const string markdown = """
            The catalogue's row `[SCH-TYP-06](cases/SCH-TYP-06.md)`, and ``a [link](missing.md) in a `span` of two``.

            ```markdown
            | [SCH-TYP-06](cases/SCH-TYP-06.md) | 491 |
            ```

            ~~~~text
            [missing](missing.md)
            ~~~~
            """;

        var report = GuideLinks.CheckChapter(Sources(), Repository, Chapter, markdown);

        await Assert.That(Problems(report)).IsEmpty();
        await Assert.That(report.Links).IsEqualTo(0);
    }

    [Test]
    public async Task TheSlugOfAHeading_IsGitHubs()
    {
        await Assert.That(GuideLinks.Slug("The recording selector, the freshness check and Record-Tests.ps1")).IsEqualTo("the-recording-selector-the-freshness-check-and-record-testsps1");
        await Assert.That(GuideLinks.Slug("Recording stores: folder and Azure Blob")).IsEqualTo("recording-stores-folder-and-azure-blob");
        await Assert.That(GuideLinks.Slug("The pool of users and [UserRole]")).IsEqualTo("the-pool-of-users-and-userrole");
        await Assert.That(GuideLinks.Slug("Reporting:Testiny")).IsEqualTo("reportingtestiny");
        await Assert.That(GuideLinks.Slug("SeededData and the run's seed")).IsEqualTo("seededdata-and-the-runs-seed");
        await Assert.That(GuideLinks.AnchorsOf(Reference)).IsEquivalentTo(
        [
            "the-reference",
            "the-setup-of-a-project-iuiautomationsetup",
            "tests-without-a-browser-automationtest",
            "steps",
            "steps-1",
            "the-fake-editor-mode-e",
            "an-old-name",
        ]);
    }

    [Test]
    public async Task TheCheck_SkipsOutsideTheRepository_AndReadsTheGuideInIt()
    {
        // As GuideExcerptTests: without 42.mono.slnx above the test assembly's directory the check reads no guide.
        var fileSystem = new MockFileSystem();
        var directory = AppContext.BaseDirectory.TrimEnd(fileSystem.Path.DirectorySeparatorChar, fileSystem.Path.AltDirectorySeparatorChar);
        var repository = fileSystem.Path.GetDirectoryName(directory)!;
        fileSystem.AddDirectory(directory);
        fileSystem.AddFile(fileSystem.Path.Combine(repository, GuideExcerpts.GuideFolder, "01-sample.md"), new MockFileData("A [missing page](missing.md).\n"));

        var outside = GuideLinks.CheckRepository(fileSystem);
        fileSystem.AddFile(fileSystem.Path.Combine(repository, "42.mono.slnx"), new MockFileData("<Solution />"));
        var inside = GuideLinks.CheckRepository(fileSystem);

        await Assert.That(outside).IsNull();
        await Assert.That(inside).IsNotNull();
        await Assert.That(Problems(inside!)).IsEquivalentTo([$"{GuideExcerpts.GuideFolder}/01-sample.md:1: missing.md: {GuideExcerpts.GuideFolder}/missing.md does not exist"]);
    }

    [Test]
    public async Task TheCheck_ReadsEveryChapterOfTheFolder()
    {
        var fileSystem = Sources();
        fileSystem.AddFile("/repo/guide/01-first.md", new MockFileData("See [the second](02-second.md#second).\n"));
        fileSystem.AddFile("/repo/guide/02-second.md", new MockFileData("# Second\n\nBack to [the first](01-first.md#first).\n"));

        var report = GuideLinks.Check(fileSystem, Repository, "guide");
        var missing = GuideLinks.Check(fileSystem, Repository, "docs/guide");

        await Assert.That(Problems(report)).IsEquivalentTo([$"guide/02-second.md:3: 01-first.md#first: guide/01-first.md has no heading #first{Hint}"]);
        await Assert.That(report.Chapters).IsEqualTo(2);
        await Assert.That(report.Links).IsEqualTo(2);
        await Assert.That(Problems(missing)).IsEquivalentTo(["docs/guide: the guide's folder does not exist"]);
    }

    // The pages the self tests link, in a repository at /repo.
    private static MockFileSystem Sources()
    {
        return new MockFileSystem(new Dictionary<string, MockFileData>
        {
            ["/repo/42.mono.slnx"] = new("<Solution />"),
            ["/repo/docs/readme.md"] = new(Reference.ReplaceLineEndings("\r\n")),
            ["/repo/docs/specs/2026-12-19 A Spec.md"] = new("# A spec\n"),
            ["/repo/src/Run It.ps1"] = new("Write-Output 'run'\n"),
            ["/repo/guide/images/run.png"] = new([0x89, 0x50, 0x4E, 0x47]),
        });
    }

    private static List<string> Problems(GuideLinkReport report)
    {
        return report.Problems.Select(problem => problem.ToString()).ToList();
    }
}
