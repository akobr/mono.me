using _42.Testing.UI.Automation.Reporting.Repository;

namespace _42.Platform.Cli.AutomationTests.Coverage;

// The rules between the catalogue and the case files of repository mode (docs/Platform/Cli.AutomationTests/cases), on top
// of RepositoryCases.Validate, which checks the files against the tests:
//   - a row's Testiny cell is a number, or empty when the case has its file (then the test links the reference);
//   - a row whose case has a file links it from its reference, "[SCH-TYP-06](cases/Schemas/SchemaRestoreTests/SCH-TYP-06.md)",
//     and a link names the file of the row's place (<folder of Tests>/<class>/<reference>.md), which exists;
//   - every case file is the case of a row (its id is the row's reference);
//   - each row that has a file agrees with it: its id, place, title, priority, role, modes, covers and test, and the
//     Testiny id of the row is the file's only testiny alias (none for a row without one).
// The ids stay unique per system: the references (the files' ids) and the Testiny ids of the rows, which
// CatalogueTests.Catalogue_IsWellFormed checks.
public static class CatalogueCaseFiles
{
    // The links system of a file's Testiny alias, as the case files write it (links: { testiny: 491 }).
    public const string TestinySystem = "testiny";

    // The problems of a row's Testiny cell and of its link to its case file.
    public static IReadOnlyList<string> RowProblems(CatalogueCase row, RepositoryCaseCatalog files)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(files);

        var problems = new List<string>();
        var file = files.FindById(row.Reference)?.Path ?? files.FindBroken(row.Reference)?.Path;
        var expected = CaseFiles.LinkOf(row);
        if (row.HasNoTestiny && file is null)
        {
            problems.Add($"{row.Reference}: the Testiny cell is empty, and the case has no case file ({expected}); a row names its Testiny case, or its case file has the case (line {row.Line}).");
        }
        else if (!row.HasNoTestiny && row.TestinyId is null)
        {
            problems.Add($"{row.Reference}: the Testiny id '{row.Testiny}' is not a number (line {row.Line}).");
        }

        if (row.CaseFileLink is { } link)
        {
            if (!string.Equals(link, expected, StringComparison.Ordinal))
            {
                problems.Add($"{row.Reference}: the reference links {link}; the case file of the row is {expected} (line {row.Line}).");
            }
            else if (file is null)
            {
                problems.Add($"{row.Reference}: the reference links {link}, which does not exist (line {row.Line}).");
            }
        }
        else if (file is not null)
        {
            problems.Add($"{row.Reference}: the case has a case file ({CaseFiles.LinkPrefix}{file}), and the reference does not link it; write [{row.Reference}]({expected}) (line {row.Line}).");
        }

        return problems;
    }

    // The case files whose id is no row's reference, and the files with a broken front matter that no row names.
    public static IReadOnlyList<string> Orphans(Catalogue catalogue, RepositoryCaseCatalog files)
    {
        ArgumentNullException.ThrowIfNull(catalogue);
        ArgumentNullException.ThrowIfNull(files);

        var references = catalogue.Cases.Select(row => row.Reference).ToHashSet(StringComparer.Ordinal);
        return
        [
            .. files.Files
                .Select(file => (file.Path, Id: file.Case?.Id ?? RepositoryCases.IdOfFile(file.Path)))
                .Where(file => !references.Contains(file.Id))
                .Select(file => $"{file.Path}: the case {file.Id} is no row of {Catalogue.RelativePath}; a case file is the case of a row, whose reference is its id."),
        ];
    }

    // The differences between a row and its case file.
    public static IReadOnlyList<string> Compare(CatalogueCase row, RepositoryCase file)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(file);

        var differences = new List<string>();
        Same(differences, "id", file.Id, row.Reference);
        if (!string.Equals(file.Path, row.CaseFilePath, StringComparison.Ordinal))
        {
            differences.Add($"place: the file is {CaseFiles.LinkPrefix}{file.Path}, the row's case file is {CaseFiles.LinkOf(row)}.");
        }

        Same(differences, "title", file.Title, row.Title);
        Same(differences, "priority", file.Priority, row.Priority);
        Same(differences, "role", file.Text("role"), row.Role);
        Same(differences, "modes", file.List("modes"), row.Modes);
        Same(differences, "covers", file.List("covers"), row.Covers);
        Same(differences, "test", file.Test, row.CaseFileTest);

        var aliases = file.Aliases.Where(alias => string.Equals(alias.System, TestinySystem, StringComparison.OrdinalIgnoreCase)).Select(alias => alias.Id).ToList();
        IReadOnlyList<string> expected = row.HasNoTestiny ? [] : [row.Testiny];
        if (!aliases.SequenceEqual(expected, StringComparer.Ordinal))
        {
            differences.Add(row.HasNoTestiny
                ? $"links: the file has the testiny alias {string.Join(", ", aliases)}, the row no Testiny id."
                : $"links: the file's testiny alias is {(aliases.Count == 0 ? "missing" : string.Join(", ", aliases))}, the row's Testiny id is {row.Testiny} (links: {{ testiny: {row.Testiny} }}).");
        }

        return differences;
    }

    private static void Same(List<string> differences, string key, string? file, string row)
    {
        if (!string.Equals(file, row, StringComparison.Ordinal))
        {
            differences.Add($"{key}: the file has {(file is null ? "none" : $"'{file}'")}, the row '{row}'.");
        }
    }

    private static void Same(List<string> differences, string key, IReadOnlyList<string> file, IReadOnlyList<string> row)
    {
        if (!file.SequenceEqual(row, StringComparer.Ordinal))
        {
            differences.Add($"{key}: the file has [{string.Join(", ", file)}], the row [{string.Join(", ", row)}].");
        }
    }
}
