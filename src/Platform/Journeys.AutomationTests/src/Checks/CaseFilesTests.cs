using System.IO.Abstractions;
using System.Text.RegularExpressions;
using _42.Testing.UI.Automation.Reporting.Repository;
using _42.Testing.UI.Automation.Runtime.TUnit;

namespace _42.Platform.Journeys.AutomationTests.Checks;

// The case files of the journeys (docs/Platform/Journeys.AutomationTests/cases) against the journeys, by the repository's
// rules (RepositoryCases.Validate): every file parses and is named by its id, the ids are unique, each file names its
// journey, which exists in the file's folder and links the case, and every journey that links a case has its file; and
// every journey links a case ([TestCase] on the method or its class), which Validate does not check. Then the copies
// next to the assembly and the index test-cases.md. Plain TUnit tests, no target; outside the repository the first checks
// the copy next to the assembly, and the other two are skipped.
[Category(JourneyCategories.Checks)]
[Unreported]
public sealed partial class CaseFilesTests
{
    [Test]
    public void CaseFiles_MatchTheJourneys()
    {
        var fileSystem = new FileSystem();
        var folder = CaseFiles.Folder(fileSystem, CaseFiles.RepositoryRoot(fileSystem));
        var catalog = RepositoryCases.Load(folder, fileSystem);
        var journeys = CaseFiles.Tests(typeof(CaseFilesTests).Assembly);
        var problems = RepositoryCases.Validate(catalog, journeys, new JourneyAutomationSetup().TestManagementProviders)
            .Concat(journeys
                .Where(journey => !journey.Cases.Any(link => link.AppliesTo(RepositoryProvider.SystemName)))
                .Select(journey => $"{journey.Name} (Tests/{journey.Folder}) links no case; give it [TestCase(\"<id>\")] and the case file {CaseFiles.RelativePath}/{journey.CaseFolder}/<id>.md."))
            .ToList();

        if (problems.Count > 0)
        {
            Assert.Fail($"{problems.Count} problem(s) of the {catalog.Files.Count} case file(s) of {folder}:\n  {string.Join("\n  ", problems)}");
        }
    }

    // The build copies the case files next to the assembly (Reporting:Repository:CasesPath), each as it is in the
    // repository.
    [Test]
    public async Task CaseFiles_AreCopiedToTheOutput()
    {
        var fileSystem = new FileSystem();
        if (CaseFiles.RepositoryRoot(fileSystem) is not { } root)
        {
            Skip.Test($"The test assembly runs outside the repository (no {CaseFiles.SolutionFile} above {AppContext.BaseDirectory}).");
            return;
        }

        var source = CaseFiles.Folder(fileSystem, root);
        var output = CaseFiles.Folder(fileSystem, null);
        var files = RepositoryCases.Load(source, fileSystem).Files.Select(file => file.Path).ToList();
        var problems = new List<string>();
        foreach (var path in files)
        {
            var copy = fileSystem.Path.Combine(output, path);
            if (!fileSystem.File.Exists(copy))
            {
                problems.Add($"{path} is not in {output}.");
            }
            else if (await fileSystem.File.ReadAllTextAsync(copy) != await fileSystem.File.ReadAllTextAsync(fileSystem.Path.Combine(source, path)))
            {
                problems.Add($"{path} in {output} differs from the repository's; build again.");
            }
        }

        if (problems.Count > 0)
        {
            Assert.Fail($"{problems.Count} of the {files.Count} case file(s) of {CaseFiles.RelativePath} are not copied to the output (the None item with LinkBase cases in Journeys.AutomationTests.csproj):\n  {string.Join("\n  ", problems)}");
        }
    }

    // test-cases.md links every case file as cases/<path>, and links no other file of the folder or one that does not exist.
    [Test]
    public async Task TheIndex_HasEveryCase()
    {
        var fileSystem = new FileSystem();
        if (CaseFiles.RepositoryRoot(fileSystem) is not { } root)
        {
            Skip.Test($"The test assembly runs outside the repository (no {CaseFiles.SolutionFile} above {AppContext.BaseDirectory}).");
            return;
        }

        var files = RepositoryCases.Load(CaseFiles.Folder(fileSystem, root), fileSystem).Files.Select(file => file.Path).ToHashSet(StringComparer.Ordinal);
        var index = await fileSystem.File.ReadAllTextAsync(fileSystem.Path.Combine(root, CaseFiles.IndexPath.Replace('/', fileSystem.Path.DirectorySeparatorChar)));
        var links = CaseLink().Matches(index).Select(match => match.Groups["path"].Value).ToList();

        var problems = new List<string>();
        problems.AddRange(files.Where(file => !links.Contains(file)).Order(StringComparer.Ordinal).Select(file => $"{file} has no row; add one with the link cases/{file}."));
        problems.AddRange(links.Where(link => !files.Contains(link)).Distinct().Order(StringComparer.Ordinal).Select(link => $"cases/{link} is linked, and is no case file of {CaseFiles.RelativePath}."));
        problems.AddRange(links.GroupBy(link => link, StringComparer.Ordinal).Where(group => group.Count() > 1).Select(group => $"cases/{group.Key} is linked {group.Count()} times."));

        if (problems.Count > 0)
        {
            Assert.Fail($"{problems.Count} problem(s) of {CaseFiles.IndexPath} against the {files.Count} case file(s):\n  {string.Join("\n  ", problems)}");
        }
    }

    // A markdown link to a file below cases/: ](cases/<path>.md). No option: the suite's patterns are checked as the
    // ones Playwright takes (RegexOptionsTests of the admin suite).
    [GeneratedRegex(@"\]\(cases/(?<path>[^)\s]+\.md)\)")]
    private static partial Regex CaseLink();
}
