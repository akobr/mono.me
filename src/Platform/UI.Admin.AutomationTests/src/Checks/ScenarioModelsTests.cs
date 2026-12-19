using System.IO.Abstractions;
using _42.Platform.UI.Admin.AutomationTests.Narration;
using _42.Testing.UI.Automation.Runtime.Scenarios;
using _42.Testing.UI.Automation.Runtime.TUnit;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace _42.Platform.UI.Admin.AutomationTests.Checks;

// No test of the admin UI suite takes its variants from JSON models yet (<Class>.json next to <Class>.cs, JsonModels):
// the suite's narration checks (TestNarration, NarrationTests), its case snapshot (case-steps.json), its recording
// selector (RecordingSelector) and its freshness check (RecordingFreshnessCheck) read only the C# of the tests and their
// [TestCase], so a variant, its $case and its JSON would escape all four. The check fails while a class of the assembly
// has embedded JSON models (ScenarioModels.Find), or a source of the project names JsonModels; a later spec teaches the
// four tools the models and removes it (docs/Libraries/Testing/UI.Automation/specs/2026-12-19 Scenario Models as Data.md,
// section 7). A plain TUnit test, no target; the part of the sources is skipped when the test assembly runs outside the
// repository (the sources are not at hand).
[Category(PlatformCategories.Checks)]
[Unreported]
public sealed class ScenarioModelsTests
{
    // The sources of the admin UI tests, relative to the repository.
    public const string Folder = "src/Platform/UI.Admin.AutomationTests/src";

    private const string Spec = "docs/Libraries/Testing/UI.Automation/specs/2026-12-19 Scenario Models as Data.md";

    [Test]
    public async Task NoTest_TakesJsonModels_UntilTheSuitesToolsReadThem()
    {
        var problems = new List<string>();
        foreach (var type in typeof(ScenarioModelsTests).Assembly.GetTypes().OrderBy(type => type.FullName, StringComparer.Ordinal))
        {
            try
            {
                if (ScenarioModels.Find(type) is { } models)
                {
                    problems.Add($"{type.FullName} has the embedded JSON models {ScenarioModels.ResourceNameOf(type)} (of {string.Join(", ", models.Methods)}).");
                }
            }
            catch (ScenarioModelException)
            {
                problems.Add($"{type.FullName} has the embedded JSON models {ScenarioModels.ResourceNameOf(type)} (which do not parse).");
            }
        }

        var fileSystem = new FileSystem();
        var repository = NarrationTests.FindRepository(fileSystem);
        if (repository is not null)
        {
            problems.AddRange(JsonModelsUses(fileSystem, repository).Select(use => $"{use} names JsonModels."));
        }

        await Assert.That(problems).IsEmpty().Because(
            $"the admin UI suite takes no variants from JSON models yet: its narration checks, its case snapshot (case-steps.json), its recording selector and its freshness check read only the C# of the tests and their [TestCase], so a variant, its $case and its JSON would escape all four ({Spec}, section 7). Write the test as a [TestCase] method of its own until a later spec teaches the four tools the models:{Environment.NewLine}  {string.Join($"{Environment.NewLine}  ", problems)}");

        if (repository is null)
        {
            Skip.Test("The test assembly runs outside the repository, so the sources are not at hand; no class has embedded JSON models.");
        }
    }

    // "<file>:<line>" of every identifier JsonModels in the .cs files of the project's sources, without bin/ and obj/: a
    // call, a using static or an alias of it; not its name in a comment or a string.
    private static IEnumerable<string> JsonModelsUses(IFileSystem fileSystem, string repository)
    {
        var root = fileSystem.Path.Combine(repository, Folder);
        foreach (var file in fileSystem.Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            var first = fileSystem.Path.GetRelativePath(root, file).Replace('\\', '/').Split('/')[0];
            if (first is "bin" or "obj")
            {
                continue;
            }

            var relative = fileSystem.Path.GetRelativePath(repository, file).Replace('\\', '/');
            var tree = CSharpSyntaxTree.ParseText(fileSystem.File.ReadAllText(file));

            // A string, not nameof(…): that would be an identifier JsonModels in this file too.
            foreach (var name in tree.GetCompilationUnitRoot().DescendantNodes().OfType<IdentifierNameSyntax>().Where(name => name.Identifier.ValueText == "JsonModels"))
            {
                yield return $"{relative}:{name.GetLocation().GetLineSpan().StartLinePosition.Line + 1}";
            }
        }
    }
}
