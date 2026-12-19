using System.IO.Abstractions;
using System.Text;
using _42.Testing.UI.Automation.Reporting.Testiny;
using _42.Testing.UI.Automation.Reporting.Testiny.Api;
using _42.Testing.UI.Automation.Runtime.Settings;
using _42.Testing.UI.Automation.Runtime.TUnit;
using Microsoft.Extensions.Configuration;

namespace _42.Platform.Cli.AutomationTests.Coverage;

// Moves the cases of one section of the catalogue from Testiny into case files of repository mode: for every row of the
// section (EXPORT_SECTION, its name or its folder below Tests/, e.g. Schemas) it reads the row's Testiny case as markdown
// and writes docs/Platform/Cli.AutomationTests/cases/<folder of Tests>/<class>/<reference>.md (CaseFileExport): the
// front matter from the row, the Testiny precondition without the lines of the row's columns, and the Testiny steps.
// A file that is there is kept, unless EXPORT_OVERWRITE is 1 (or true). Each file is read back with the repository's
// parser before it is written, and the run fails with every problem; what Testiny says otherwise than the row (a stale
// Covers or Automated line, another title) is printed as a note, and the file follows the row. Explicit: it runs only
// when a filter selects it, with Reporting:Testiny (the recording profile has it; UITESTS_PROFILE names others) and its
// API key (the user secrets, or UITESTS_Reporting__Testiny__ApiKey). It only reads Testiny:
// EXPORT_SECTION=Schemas UITESTS_PROFILE=recording dotnet run --project src/Platform/Cli.AutomationTests/src -- --treenode-filter "/*/*/TestinyCaseExport/*" --output Detailed
[Explicit]
[Category(CliCategories.Coverage)]
[Unreported]
public sealed class TestinyCaseExport
{
    public const string SectionVariable = "EXPORT_SECTION";
    public const string OverwriteVariable = "EXPORT_OVERWRITE";

    private const string DefaultProfile = "recording";

    [Test]
    public async Task ExportCaseFiles(CancellationToken cancellationToken)
    {
        var fileSystem = new FileSystem();
        var root = RepositoryRoot.Find(fileSystem) ?? throw new InvalidOperationException($"The test assembly runs outside the repository (no {RepositoryRoot.SolutionFile} above {AppContext.BaseDirectory}).");
        var catalogue = Catalogue.Parse(await fileSystem.File.ReadAllTextAsync(fileSystem.Path.Combine(root, Catalogue.RelativePath), cancellationToken));
        var sectionName = Environment.GetEnvironmentVariable(SectionVariable);
        var section = CaseFileExport.FindSection(catalogue, sectionName)
            ?? throw new InvalidOperationException($"{SectionVariable} names no section of {Catalogue.RelativePath} ('{sectionName}'); the sections: {string.Join(", ", catalogue.Sections.Select(item => item.FolderName))}.");
        var overwrite = Environment.GetEnvironmentVariable(OverwriteVariable) is "1" || string.Equals(Environment.GetEnvironmentVariable(OverwriteVariable), "true", StringComparison.OrdinalIgnoreCase);

        var settings = UiAutomationSettingsLoader.Load(new UiAutomationSettingsOptions
        {
            UserSecretsAssembly = typeof(TestinyCaseExport).Assembly,
            Profile = Environment.GetEnvironmentVariable(UiAutomationSettingsLoader.ProfileVariable) ?? DefaultProfile,
            Parameters = TestParameters.Read(),
        });
        var options = TestinyReporterProvider.BindOptions(settings.Configuration.GetSection(TestinyOptions.SectionName));

        // The client bounds every request itself (RequestTimeoutSeconds).
        using var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        var source = new TestinyStepSource(new TestinyClient(http, options), options);
        var folder = fileSystem.Path.Combine(root, CaseFiles.RelativePath);
        var written = new List<string>();
        var kept = new List<string>();
        var notes = new List<string>();
        var problems = new List<string>();
        foreach (var row in catalogue.Cases.Where(row => row.Section == section))
        {
            var path = fileSystem.Path.Combine(folder, row.CaseFilePath);
            if (fileSystem.File.Exists(path) && !overwrite)
            {
                kept.Add(row.CaseFilePath);
                continue;
            }

            if (row.HasNoTestiny)
            {
                problems.Add($"{row}: the row has no Testiny id, and its case file {CaseFiles.LinkOf(row)} does not exist.");
                continue;
            }

            if (await source.GetCaseMarkdownAsync(row.Testiny, cancellationToken) is not { } testCase)
            {
                problems.Add($"{row}: Testiny project {options.ProjectId} has no case {row.Testiny}.");
                continue;
            }

            var rowNotes = new List<string>();
            if (!string.Equals(testCase.Title?.Trim(), row.Title, StringComparison.Ordinal))
            {
                rowNotes.Add($"the Testiny title is '{testCase.Title}'; the row's (and the file's) is '{row.Title}'.");
            }

            if (testCase.Steps.Count == 0)
            {
                problems.Add($"{row}: the Testiny case has no steps.");
                continue;
            }

            var preconditions = CaseFileExport.Preconditions(row, testCase.Precondition, rowNotes);
            var text = CaseFileExport.Render(row, preconditions, testCase.Steps);
            var fileProblems = CaseFileExport.Check(row, text, preconditions, testCase.Steps);
            if (fileProblems.Count > 0)
            {
                problems.Add($"{row}: the case file {CaseFiles.LinkOf(row)} would not read back right, so it is not written:\n    {string.Join("\n    ", fileProblems)}");
                continue;
            }

            fileSystem.Directory.CreateDirectory(fileSystem.Path.GetDirectoryName(path)!);
            await fileSystem.File.WriteAllTextAsync(path, text.Replace("\n", "\r\n", StringComparison.Ordinal), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), cancellationToken);
            written.Add(row.CaseFilePath);
            notes.AddRange(rowNotes.Select(note => $"{row}: {note}"));
        }

        var report = new StringBuilder();
        report.AppendLine($"The section {section.Name} ({section.FolderName}) of {Catalogue.RelativePath} into {CaseFiles.RelativePath}:");
        report.AppendLine($"  {written.Count} written{(written.Count == 0 ? "." : ":")}");
        written.ForEach(file => report.AppendLine($"    {file}"));
        report.AppendLine($"  {kept.Count} kept, there already ({OverwriteVariable}=1 writes them again){(kept.Count == 0 ? "." : ":")}");
        kept.ForEach(file => report.AppendLine($"    {file}"));
        report.AppendLine($"  {notes.Count} note(s), where Testiny differs from the row{(notes.Count == 0 ? "." : ":")}");
        notes.ForEach(note => report.AppendLine($"    {note}"));
        Console.WriteLine(report.ToString());

        if (problems.Count > 0)
        {
            Assert.Fail($"{problems.Count} case(s) of the section {section.Name} are not exported:\n  {string.Join("\n  ", problems)}");
        }
    }
}
