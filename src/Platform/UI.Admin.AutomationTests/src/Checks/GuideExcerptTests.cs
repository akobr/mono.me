using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;
using _42.Testing.UI.Automation.Runtime.TUnit;

namespace _42.Platform.UI.Admin.AutomationTests.Checks;

// The examples of the guide (docs/Libraries/Testing/UI.Automation/guide/) are excerpts of the code as the repository has
// it, or sketches of a phase to come (GuideExcerpts): a rename or a refactor that breaks an example fails here instead of
// leaving the guide wrong. Plain TUnit tests, no target; the check of the guide is skipped when the test assembly runs
// outside the repository (the guide and the sources are not at hand), its self tests run on a MockFileSystem.
[Category(PlatformCategories.Checks)]
[Unreported]
public sealed class GuideExcerptTests
{
    private const string Spec = "docs/Libraries/Testing/UI.Automation/specs/2026-12-19 tHolistic Development Guide.md";

    private const string Repository = "/repo";

    private const string Chapter = "guide/01-sample.md";

    private const string NoMarker = "put <!-- excerpt: <path>#<selector> --> before it, or <!-- sketch: Phase N --> for the code of a phase to come";

    private const string NoFence = "the marker has no fence: a fenced code block follows a marker, after at most one blank line";

    private const string SampleSource = """
        using System;

        namespace Sample;

        // The sources of the self tests.
        public sealed class Sample
        {
            public Sample(int count)
            {
                Count = count;
            }

            public int Count { get; }

            /// <summary>A documentation comment is not part of an excerpt.</summary>
            [Obsolete("An attribute is.")]
            public int Twice()
            {
                // So is a comment inside.
                return Count * 2;
            }

            public void Overloaded()
            {
            }

            public void Overloaded(int value)
            {
            }

            public sealed class Nested
            {
                public string Name { get; } = "nested";
            }
        }
        """;

    private const string SampleSettings = """
        {
          // The target of a run.
          "Target": {
            "BaseUrl": "",
            "Organization": "automation",
          },
          "Users": {
            "Pool": [
              { "Name": "reader-1" },
              { "Name": "reader-2", "Role": "Reader" },
            ],
          },
        }
        """;

    private const string SampleCase = """
        ---
        id: 1001
        title: A sample case
        ---

        ## Steps

        1. Open the sample.
           Expected: The sample opens.
        """;

    private const string MatchingMembers = """
        # A chapter

        The method, its attribute and the comment inside it:

        <!-- excerpt: src/Sample/Sample.cs#Twice -->
        ```csharp
        [Obsolete("An attribute is.")]
        public int Twice()
        {
            // So is a comment inside.
            return Count * 2;
        }
        ```

        - A property of a nested type, in a list and indented as in its source:

          <!-- excerpt: src/Sample/Sample.cs#Nested.Name -->

          ```cs
                  public string Name { get; } = "nested";
          ```

        The constructor, as Type.Type, and the nested type:

        <!-- excerpt: src/Sample/Sample.cs#Sample.Sample -->
        ```csharp
        public Sample(int count)
        {
            Count = count;
        }
        ```

        <!-- excerpt: src/Sample/Sample.cs#Sample.Nested -->
        ```csharp
        public sealed class Nested
        {
            public string Name { get; } = "nested";
        }
        ```
        """;

    // The phases a sketch of the self tests may show: no phase of the roadmap is to come, so they pass a phase of their own.
    private static readonly IReadOnlySet<int> PhaseSevenToCome = new HashSet<int> { 7 };

    [Test]
    public async Task TheGuidesExamples_ShowTheCode_AsTheRepositoryHasIt()
    {
        if (GuideExcerpts.CheckRepository(new FileSystem()) is not { } report)
        {
            Skip.Test("The test assembly runs outside the repository, so the guide and the sources are not at hand.");
            throw new InvalidOperationException("Unreachable.");
        }

        Console.WriteLine($"The guide ({GuideExcerpts.GuideFolder}): {report.Chapters} chapters, {report.Excerpts} excerpts, {report.Sketches.Count} sketches.");
        foreach (var sketch in report.Sketches)
        {
            Console.WriteLine($"  sketch {sketch}");
        }

        var problems = report.Problems.Select(problem => problem.ToString()).ToList();
        await Assert.That(problems).IsEmpty().Because(
            $"every example of the guide is an excerpt of the code as the repository has it, or a sketch of a phase to come ({Spec}, section 3); fix the fence from its source, or the marker:{Environment.NewLine}  {string.Join($"{Environment.NewLine}  ", problems)}");
    }

    [Test]
    public async Task AnExcerpt_OfACSharpMember_MatchesApartFromIndentation()
    {
        var report = GuideExcerpts.CheckChapter(Sources(), Repository, Chapter, MatchingMembers);

        await Assert.That(Problems(report)).IsEmpty();
        await Assert.That(report.Excerpts).IsEqualTo(4);
    }

    [Test]
    public async Task AnExcerpt_OfAJsonPath_IsComparedAsJson()
    {
        const string markdown = """
            <!-- excerpt: settings/testsettings.json#$.Target -->
            ```json
            { "Organization": "automation", "BaseUrl": "" }
            ```

            <!-- excerpt: settings/testsettings.json#$.Users.Pool[1] -->

            ```jsonc
            {
              // The second user of the pool.
              "Name": "reader-2",
              "Role": "Reader",
            }
            ```

            <!-- excerpt: settings/testsettings.json#$.Users.Pool[0].Name -->
            ```json
            "reader-1"
            ```

            <!-- excerpt: settings/testsettings.json#$['Users'].Pool -->
            ```json
            [{ "Name": "reader-1" }, { "Role": "Reader", "Name": "reader-2" }]
            ```
            """;

        var report = GuideExcerpts.CheckChapter(Sources(), Repository, Chapter, markdown);

        await Assert.That(Problems(report)).IsEmpty();
        await Assert.That(report.Excerpts).IsEqualTo(4);
    }

    [Test]
    public async Task AnExcerpt_OfAWholeFile_IsComparedAsText()
    {
        // Trailing whitespace and the final blank lines do not count; the second fence changes a line.
        var markdown = """
            <!-- excerpt: cases/1001.md -->
            ````markdown
            ---
            id: 1001
            title: A sample case
            ---

            ## Steps

            1. Open the sample.<spaces>
               Expected: The sample opens.

            ````

            <!-- excerpt: cases/1001.md -->
            ```markdown
            ---
            id: 1001
            title: A sample case
            ---

            ## Steps

            1. Open the sample.
               Expected: It opens.
            ```
            """.Replace("<spaces>", "   ", StringComparison.Ordinal);

        var report = GuideExcerpts.CheckChapter(Sources(), Repository, Chapter, markdown);

        await Assert.That(Problems(report)).IsEquivalentTo(
        [
            $"{Chapter}:15: the fence differs from cases/1001.md: line 25 has \"   Expected: It opens.\" where line 9 of the source has \"   Expected: The sample opens.\"",
        ]);
        await Assert.That(report.Excerpts).IsEqualTo(2);
    }

    [Test]
    public async Task AChangedMember_FailsWithTheFirstLineThatDiffers()
    {
        const string markdown = """
            <!-- excerpt: src/Sample/Sample.cs#Twice -->
            ```csharp
            [Obsolete("An attribute is.")]
            public int Twice()
            {
                // So is a comment inside.
                return Count * 3;
            }
            ```

            <!-- excerpt: src/Sample/Sample.cs#Count -->
            ```csharp
            public int Count { get; set; }
            ```

            <!-- excerpt: src/Sample/Sample.cs#Sample.Sample -->
            ```csharp
            public Sample(int count)
            {
                Count = count;
            ```

            <!-- excerpt: src/Sample/Sample.cs#Sample.Nested -->
            ```csharp
            /// <summary>A nested type.</summary>
            public sealed class Nested
            {
                public string Name { get; } = "nested";
            }
            ```
            """;

        var report = GuideExcerpts.CheckChapter(Sources(), Repository, Chapter, markdown);

        await Assert.That(Problems(report)).IsEquivalentTo(
        [
            $"{Chapter}:1: the fence differs from src/Sample/Sample.cs#Twice: line 7 has \"    return Count * 3;\" where line 20 of the source has \"    return Count * 2;\"",
            $"{Chapter}:11: the fence differs from src/Sample/Sample.cs#Count: line 13 has \"public int Count {{ get; set; }}\" where line 13 of the source has \"public int Count {{ get; }}\"",
            $"{Chapter}:16: the fence differs from src/Sample/Sample.cs#Sample.Sample: the fence ends at line 21, where line 11 of the source goes on with \"}}\"",
            $"{Chapter}:23: the fence differs from src/Sample/Sample.cs#Sample.Nested: line 25 has \"/// <summary>A nested type.</summary>\" where line 31 of the source has \"public sealed class Nested\"",
        ]);
    }

    [Test]
    public async Task AMissingMember_AnAmbiguousMember_AndAMissingFile_FailAtOnce()
    {
        const string markdown = """
            <!-- excerpt: src/Sample/Sample.cs#Thrice -->
            ```csharp
            public int Thrice() => Count * 3;
            ```

            <!-- excerpt: src/Sample/Sample.cs#Overloaded -->
            ```csharp
            public void Overloaded()
            {
            }
            ```

            <!-- excerpt: src/Sample/Missing.cs#Twice -->
            ```csharp
            public int Twice() => Count * 2;
            ```

            <!-- excerpt: src/Sample/Sample.cs#Nested.Name.Length -->
            ```csharp
            public int Length => Name.Length;
            ```

            <!-- excerpt: src/Sample/Sample.cs#Sample.Twice() -->
            ```csharp
            public int Twice()
            ```

            <!-- excerpt: ../outside/Sample.cs#Twice -->
            ```csharp
            public int Twice()
            ```
            """;

        var report = GuideExcerpts.CheckChapter(Sources(), Repository, Chapter, markdown);

        await Assert.That(Problems(report)).IsEquivalentTo(
        [
            $"{Chapter}:1: src/Sample/Sample.cs declares no Thrice",
            $"{Chapter}:6: Overloaded names 2 declarations of src/Sample/Sample.cs (lines 23, 27), such as overloads: excerpt another member, whose name is its own",
            $"{Chapter}:13: the excerpt's file src/Sample/Missing.cs does not exist",
            $"{Chapter}:18: src/Sample/Sample.cs declares no Nested.Name.Length",
            $"{Chapter}:23: Sample.Twice() is not a C# name of src/Sample/Sample.cs: 'Name' or 'Type.Name' (a constructor is 'Type.Type')",
            $"{Chapter}:28: the excerpt's path ../outside/Sample.cs is not a path in the repository, relative to its root and with '/'",
        ]);
        await Assert.That(report.Excerpts).IsEqualTo(6);
    }

    [Test]
    public async Task AJsonPath_ThatIsMissing_OrWhoseValueDiffers_Fails()
    {
        const string markdown = """
            <!-- excerpt: settings/testsettings.json#$.Target.Project -->
            ```json
            "automation"
            ```

            <!-- excerpt: settings/testsettings.json#$.Users.Pool[1] -->
            ```json
            { "Name": "reader-2", "Role": "Contributor" }
            ```

            <!-- excerpt: settings/testsettings.json#$.Users.Pool[2] -->
            ```json
            { "Name": "reader-3" }
            ```

            <!-- excerpt: settings/testsettings.json#$.Target -->
            ```json
            { "BaseUrl": "", "Organization": "automation", "Project": "first" }
            ```

            <!-- excerpt: settings/testsettings.json#$.Users.Pool -->
            ```json
            [{ "Name": "reader-1" }]
            ```

            <!-- excerpt: settings/testsettings.json#Target.BaseUrl -->
            ```json
            ""
            ```

            <!-- excerpt: settings/testsettings.json#$.Target.BaseUrl -->
            ```json
            { "BaseUrl": ""
            ```
            """;

        var report = GuideExcerpts.CheckChapter(Sources(), Repository, Chapter, markdown);

        // The message of System.Text.Json after "is not JSON:" is its own.
        await Assert.That(Problems(report).Select(problem => problem.Split(" is not JSON: ")[0])).IsEquivalentTo(
        [
            $"{Chapter}:1: settings/testsettings.json has no $.Target.Project: $.Target has no property Project",
            $"{Chapter}:6: the fence differs from settings/testsettings.json#$.Users.Pool[1] at $.Users.Pool[1].Role: the fence has \"Contributor\", the source has \"Reader\"",
            $"{Chapter}:11: settings/testsettings.json has no $.Users.Pool[2]: $.Users.Pool has 2 items",
            $"{Chapter}:16: the fence differs from settings/testsettings.json#$.Target at $.Target.Project: the fence has \"first\", the source has nothing",
            $"{Chapter}:21: the fence differs from settings/testsettings.json#$.Users.Pool at $.Users.Pool: the fence has 1 item, the source has 2 items",
            $"{Chapter}:26: Target.BaseUrl is not a JSON path of settings/testsettings.json: '$.a.b', with '[n]' for an array item",
            $"{Chapter}:31: the fence",
        ]);
    }

    [Test]
    public async Task ASketch_OfAPhaseThatIsDone_Fails_AndEverySketchIsListed()
    {
        const string markdown = """
            <!-- sketch: Phase 7 -->
            ```csharp
            var steps = new SignInSteps(page);
            ```

            <!-- sketch: Phase 2 -->
            ```csharp
            var store = new FolderRecordingStore("recordings");
            ```

            <!-- sketch: Phase 9 -->
            ```json
            { "phase": 9 }
            ```
            """;

        var report = GuideExcerpts.CheckChapter(Sources(), Repository, Chapter, markdown, PhaseSevenToCome);

        await Assert.That(Problems(report)).IsEquivalentTo(
        [
            $"{Chapter}:6: a sketch of Phase 2, which is done: show its code by an excerpt (<!-- excerpt: <path>#<selector> -->)",
            $"{Chapter}:11: a sketch of Phase 9: a sketch shows only the code of a phase to come, Phase 7",
        ]);
        await Assert.That(report.Sketches.Select(sketch => sketch.ToString())).IsEquivalentTo(
        [
            $"{Chapter}:1: Phase 7",
            $"{Chapter}:6: Phase 2",
            $"{Chapter}:11: Phase 9",
        ]);
    }

    [Test]
    public async Task ASketch_WithNoPhaseToCome_Fails_AndTheJourneysAreDone()
    {
        // The default sets: Phase 6, the journeys, is done, and no phase is to come, so every sketch is a problem.
        const string markdown = """
            <!-- sketch: Phase 6 -->
            ```csharp
            public abstract class JourneyTest : UiTest;
            ```

            <!-- sketch: Phase 7 -->
            ```csharp
            var next = true;
            ```
            """;

        var report = GuideExcerpts.CheckChapter(Sources(), Repository, Chapter, markdown);

        await Assert.That(GuideExcerpts.PhasesToCome).IsEmpty();
        await Assert.That(Problems(report)).IsEquivalentTo(
        [
            $"{Chapter}:1: a sketch of Phase 6, which is done: show its code by an excerpt (<!-- excerpt: <path>#<selector> -->)",
            $"{Chapter}:6: a sketch of Phase 7: a sketch shows only the code of a phase to come, and no phase is to come",
        ]);
        await Assert.That(report.Sketches.Count).IsEqualTo(2);
    }

    [Test]
    public async Task AFenceOfCSharpOrJson_WithoutAMarker_Fails_AndAMarkerWithoutAFence()
    {
        // A shell command needs no marker, and a marker inside a fence is the fence's text.
        const string markdown = """
            ```csharp
            var unmarked = true;
            ```

            ```json
            { "unmarked": true }
            ```

            ```bash
            dotnet test --project src/Platform/UI.Admin.AutomationTests/src
            ```

            ````markdown
            <!-- excerpt: src/Sample/Sample.cs#Thrice -->
            ```csharp
            public int Thrice() => Count * 3;
            ```
            ````

            <!-- excerpt: src/Sample/Sample.cs#Twice -->

            Text, where a fence should be.

            <!-- sketch: Phase 7 -->


            ```csharp
            var tooFar = true;
            ```

            <!-- excerpt src/Sample/Sample.cs#Count -->
            ```csharp
            public int Count { get; }
            ```

            <!-- excerpt: src/Sample/Sample.cs#Count -->
            """;

        var report = GuideExcerpts.CheckChapter(Sources(), Repository, Chapter, markdown, PhaseSevenToCome);

        await Assert.That(Problems(report)).IsEquivalentTo(
        [
            $"{Chapter}:1: a csharp fence without a marker: {NoMarker}",
            $"{Chapter}:5: a json fence without a marker: {NoMarker}",
            $"{Chapter}:20: {NoFence}",
            $"{Chapter}:24: {NoFence}",
            $"{Chapter}:27: a csharp fence without a marker: {NoMarker}",
            $"{Chapter}:31: the marker does not read as <!-- excerpt: <path>#<selector> --> or <!-- sketch: Phase N -->",
            $"{Chapter}:36: {NoFence}",
        ]);
        await Assert.That(report.Excerpts).IsEqualTo(0);
    }

    [Test]
    public async Task TheCheck_ReadsEveryChapterOfTheFolder()
    {
        var fileSystem = Sources();
        fileSystem.AddFile("/repo/guide/01-first.md", new MockFileData(MatchingMembers));
        fileSystem.AddFile("/repo/guide/02-second.md", new MockFileData("<!-- excerpt: src/Sample/Sample.cs#Count -->\n```csharp\npublic int Count { get; }\n"));
        fileSystem.AddFile("/repo/guide/notes/03-third.md", new MockFileData("```cs\nvar unmarked = true;\n```\n"));
        fileSystem.AddFile("/repo/guide/images/diagram.txt", new MockFileData("```csharp\nnot a chapter\n```\n"));

        var report = GuideExcerpts.Check(fileSystem, Repository, "guide");
        var missing = GuideExcerpts.Check(fileSystem, Repository, "docs/guide");

        await Assert.That(Problems(report)).IsEquivalentTo(
        [
            "guide/02-second.md:2: the fence is not closed: a line of 3 or more ` closes it",
            $"guide/notes/03-third.md:1: a cs fence without a marker: {NoMarker}",
        ]);
        await Assert.That(report.Chapters).IsEqualTo(3);
        await Assert.That(report.Excerpts).IsEqualTo(5);
        await Assert.That(Problems(missing)).IsEquivalentTo(["docs/guide: the guide's folder does not exist"]);
    }

    [Test]
    public async Task TheCheck_SkipsOutsideTheRepository_AndReadsTheGuideInIt()
    {
        // The test assembly's directory and a folder above it: without 42.mono.slnx above the directory there is no
        // repository, so the check reads no guide (and the test skips); with it, the check reads the guide there.
        var fileSystem = new MockFileSystem();
        var directory = AppContext.BaseDirectory.TrimEnd(fileSystem.Path.DirectorySeparatorChar, fileSystem.Path.AltDirectorySeparatorChar);
        var repository = fileSystem.Path.GetDirectoryName(directory)!;
        fileSystem.AddDirectory(directory);
        fileSystem.AddFile(fileSystem.Path.Combine(repository, GuideExcerpts.GuideFolder, "01-sample.md"), new MockFileData("```csharp\nvar unmarked = true;\n```\n"));

        var outside = GuideExcerpts.CheckRepository(fileSystem);
        fileSystem.AddFile(fileSystem.Path.Combine(repository, "42.mono.slnx"), new MockFileData("<Solution />"));
        var inside = GuideExcerpts.CheckRepository(fileSystem);

        await Assert.That(outside).IsNull();
        await Assert.That(inside).IsNotNull();
        await Assert.That(Problems(inside!)).IsEquivalentTo([$"{GuideExcerpts.GuideFolder}/01-sample.md:1: a csharp fence without a marker: {NoMarker}"]);
    }

    // The sources of the self tests in a repository at /repo; the C# source with CRLF, as Git on Windows checks it out.
    private static MockFileSystem Sources()
    {
        return new MockFileSystem(new Dictionary<string, MockFileData>
        {
            ["/repo/42.mono.slnx"] = new("<Solution />"),
            ["/repo/src/Sample/Sample.cs"] = new(SampleSource.ReplaceLineEndings("\r\n")),
            ["/repo/settings/testsettings.json"] = new(SampleSettings),
            ["/repo/cases/1001.md"] = new(SampleCase.ReplaceLineEndings("\n")),
        });
    }

    private static List<string> Problems(GuideExcerptReport report)
    {
        return report.Problems.Select(problem => problem.ToString()).ToList();
    }
}
