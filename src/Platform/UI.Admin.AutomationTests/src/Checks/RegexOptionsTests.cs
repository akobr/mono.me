using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;
using _42.Platform.UI.Admin.AutomationTests.Narration;
using _42.Testing.UI.Automation.Runtime.TUnit;

namespace _42.Platform.UI.Admin.AutomationTests.Checks;

// The regex options of the test code are the ones Playwright takes (RegexOptionsCheck): the sources of this project
// and of the shared Platform library, whose steps run in these tests too. Plain TUnit tests, no target; skipped when
// the test assembly runs outside the repository (the sources are not at hand).
[Category(PlatformCategories.Checks)]
[Unreported]
public sealed class RegexOptionsTests
{
    // The folders whose code reaches Playwright in the admin UI tests, relative to the repository.
    public static readonly IReadOnlyList<string> Folders =
    [
        "src/Platform/UI.Admin.AutomationTests/src",
        "src/Platform/Automation.Shared/src",
    ];

    private const string Sample = """
        using System.Text.RegularExpressions;

        public static partial class Sample
        {
            public static Regex Format(string format) => new Regex(Regex.Escape(format) + @"\s*$", RegexOptions.CultureInvariant);

            public static Regex Words() => new("words", RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.Singleline | RegexOptions.Compiled);

            [GeneratedRegex("name", RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.ExplicitCapture)]
            public static partial Regex Name();

            // RegexOptions.NonBacktracking in a comment, and "RegexOptions.RightToLeft" in a string, are no options.
            public const string Text = "RegexOptions.RightToLeft";
        }
        """;

    [Test]
    public async Task TheRegexOptions_OfTheTestCode_ArePlaywrights()
    {
        var fileSystem = new FileSystem();
        if (NarrationTests.FindRepository(fileSystem) is not { } repository)
        {
            Skip.Test("The test assembly runs outside the repository, so the sources are not at hand.");
            throw new InvalidOperationException("Unreachable.");
        }

        var problems = Folders
            .SelectMany(folder => RegexOptionsCheck.Read(fileSystem, repository, folder))
            .Select(item => $"{item.File}:{item.Line}: RegexOptions.{item.Option} is an option Playwright refuses (\"Unsupported RegularExpression flags\" when the call runs); use only {string.Join(", ", RegexOptionsCheck.PlaywrightOptions)}.")
            .ToList();

        await Assert.That(problems).IsEmpty().Because(string.Join(Environment.NewLine, problems));
    }

    [Test]
    public async Task TheCheck_FindsTheOptionsPlaywrightRefuses()
    {
        var refused = RegexOptionsCheck.Parse("Sample.cs", Sample);

        await Assert.That(refused.Select(item => $"{item.File}:{item.Line}: {item.Option}")).IsEquivalentTo(
        [
            "Sample.cs:5: CultureInvariant",
            "Sample.cs:9: ExplicitCapture",
        ]);
    }

    [Test]
    public async Task TheCheck_ReadsTheFolder_WithoutItsBuildOutput()
    {
        var fileSystem = new MockFileSystem(new Dictionary<string, MockFileData>
        {
            ["/repo/project/src/Pages/Sample.cs"] = new(Sample),
            ["/repo/project/src/Pages/Clean.cs"] = new("var regex = new Regex(\"x\", RegexOptions.IgnoreCase);"),
            ["/repo/project/src/obj/Debug/RegexGenerator.g.cs"] = new("var options = RegexOptions.CultureInvariant;"),
            ["/repo/project/src/bin/Debug/Copy.cs"] = new("var options = RegexOptions.CultureInvariant;"),
        });

        var refused = RegexOptionsCheck.Read(fileSystem, "/repo", "project/src");

        await Assert.That(refused.Select(item => $"{item.File}:{item.Line}: {item.Option}")).IsEquivalentTo(
        [
            "project/src/Pages/Sample.cs:5: CultureInvariant",
            "project/src/Pages/Sample.cs:9: ExplicitCapture",
        ]);
    }
}
