using System.IO.Abstractions;
using _42.Testing.UI.Automation.Reporting.Repository;

namespace _42.Platform.Cli.AutomationTests.Coverage;

// The case files of repository mode (docs/Platform/Cli.AutomationTests/cases) against the suite's tests, by the
// repository's rules (RepositoryCases.Validate): every file parses and is named by its id, the ids and aliases are
// unique, each file names its test, which exists in the file's folder and links the case (by its reference or its
// Testiny alias; a variant by its $case), and a test that links a reference has its file. The tests are those of
// Tests/, one per variant of the JSON models (CaseFiles.Tests). The rows of the catalogue against the files are
// CatalogueTests'. Plain TUnit tests, no target; outside the repository they check the copy next to the assembly.
[Category(CliCategories.Coverage)]
public sealed class CaseFilesTests
{
    [Test]
    public void CaseFiles_MatchTheTests()
    {
        var fileSystem = new FileSystem();
        var folder = CaseFiles.Folder(fileSystem, RepositoryRoot.Find(fileSystem));
        var catalog = RepositoryCases.Load(folder, fileSystem);
        var problems = RepositoryCases.Validate(catalog, CaseFiles.Tests(typeof(CaseFilesTests).Assembly), new CliAutomationSetup().TestManagementProviders);

        if (problems.Count > 0)
        {
            Assert.Fail($"{problems.Count} problem(s) of the {catalog.Files.Count} case file(s) of {folder}:\n  {string.Join("\n  ", problems)}");
        }
    }

    // The build copies the case files next to the assembly (Reporting:Repository:CasesPath of the recording profile),
    // each as it is in the repository; skipped outside it.
    [Test]
    public async Task CaseFiles_AreCopiedToTheOutput()
    {
        var fileSystem = new FileSystem();
        if (RepositoryRoot.Find(fileSystem) is not { } root)
        {
            Skip.Test($"The test assembly runs outside the repository (no {RepositoryRoot.SolutionFile} above {AppContext.BaseDirectory}).");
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
            Assert.Fail($"{problems.Count} of the {files.Count} case file(s) of {CaseFiles.RelativePath} are not copied to the output (the None item with LinkBase cases in Cli.AutomationTests.csproj):\n  {string.Join("\n  ", problems)}");
        }
    }
}
