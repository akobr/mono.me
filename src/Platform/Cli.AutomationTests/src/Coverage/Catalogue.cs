using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace _42.Platform.Cli.AutomationTests.Coverage;

// docs/Platform/Cli.AutomationTests/test-cases.md parsed: the sections with their folders (the "Cases per section" table),
// and every case row of the section tables: Reference (plain, or a link to its case file of repository mode,
// "[SCH-TYP-06](cases/Schemas/SchemaRestoreTests/SCH-TYP-06.md)"), Testiny id (empty for a case only its file has), title,
// priority, role, modes, Covers and the planned test method, with the class of its sub-folder heading
// ("### Device Code (`DeviceCodeSignInTests`)").
public sealed partial class Catalogue
{
    public const string RelativePath = "docs/Platform/Cli.AutomationTests/test-cases.md";

    public static readonly IReadOnlyList<string> Priorities = ["Elementary", "High", "Medium", "Low"];

    public static readonly IReadOnlyList<string> Roles = ["Any", "Reader", "Contributor", "Editor", "Secrets", "Admin", "Owner", "Machine"];

    public static readonly IReadOnlyList<string> PlainModes = ["U", "F", "M", "T", "E", "P"];

    // The longest $name of a variant (ScenarioModels).
    private const int MaxVariantLength = 40;

    private Catalogue(IReadOnlyList<CatalogueSection> sections, IReadOnlyList<CatalogueCase> cases, IReadOnlyList<string> problems)
    {
        Sections = sections;
        Cases = cases;
        Problems = problems;
    }

    public IReadOnlyList<CatalogueSection> Sections { get; }

    public IReadOnlyList<CatalogueCase> Cases { get; }

    // What does not parse: a row with another number of cells, a row outside a section or a sub-folder heading.
    public IReadOnlyList<string> Problems { get; }

    public static Catalogue Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var sections = new List<CatalogueSection>();
        var cases = new List<CatalogueCase>();
        var problems = new List<string>();
        CatalogueSection? section = null;
        string? className = null;
        string? subFolder = null;

        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        for (var index = 0; index < lines.Length; index++)
        {
            var line = lines[index];
            var number = index + 1;

            if (SectionRow().Match(line) is { Success: true } sectionRow)
            {
                sections.Add(new CatalogueSection(sectionRow.Groups["name"].Value.Trim(), sectionRow.Groups["folder"].Value.Trim(), int.Parse(sectionRow.Groups["count"].Value, CultureInfo.InvariantCulture)));
                continue;
            }

            if (line.StartsWith("## ", StringComparison.Ordinal))
            {
                var name = line[3..].Trim();
                section = sections.FirstOrDefault(known => known.Name == name);
                className = null;
                subFolder = null;
                continue;
            }

            if (line.StartsWith("### ", StringComparison.Ordinal))
            {
                var heading = ClassHeading().Match(line);
                className = heading.Success ? heading.Groups["class"].Value : null;
                subFolder = heading.Success ? heading.Groups["title"].Value.Trim() : line[4..].Trim();
                if (section is not null && !heading.Success)
                {
                    problems.Add($"line {number}: the sub-folder heading '{line.Trim()}' names no test class (\"### <Title> (`<Class>`)\").");
                }

                continue;
            }

            if (!CaseRow().IsMatch(line))
            {
                continue;
            }

            var cells = Cells(line);
            if (cells.Count != 8)
            {
                problems.Add($"line {number}: a case row with {cells.Count} cells instead of 8: {line.Trim()}");
                continue;
            }

            if (section is null || className is null)
            {
                problems.Add($"line {number}: {cells[0]} is outside a section of the \"Cases per section\" table or a sub-folder heading with its class.");
                continue;
            }

            var test = cells[7].Trim('`', ' ');
            if (TestProblem(test, className) is { } problem)
            {
                problems.Add($"line {number}: {cells[0]}: {problem}");
                continue;
            }

            var cell = TestCell().Match(test);
            var reference = LinkedReference().Match(cells[0]);
            cases.Add(new CatalogueCase
            {
                Reference = reference.Success ? reference.Groups["reference"].Value : cells[0],
                CaseFileLink = reference.Success ? reference.Groups["link"].Value : null,
                Testiny = cells[1],
                Title = cells[2],
                Priority = cells[3],
                Role = cells[4],
                Modes = [.. cells[5].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)],
                Covers = [.. BacktickedToken().Matches(cells[6]).Select(match => match.Groups[1].Value.Trim())],
                Method = cell.Groups["method"].Value,
                Variant = cell.Groups["variant"].Success ? cell.Groups["variant"].Value : null,
                Section = section,
                SubFolder = subFolder ?? string.Empty,
                ClassName = cell.Groups["class"].Success ? cell.Groups["class"].Value : className,
                Line = number,
            });
        }

        return new Catalogue(sections, cases, problems);
    }

    // What is wrong with the Test cell, or null. Its forms: "<Method>", a method of the heading's class; "<Method>(<variant>)",
    // a variant of the JSON models of a method of that class; "<Class>.<Method>(<variant>)", a variant of a method of
    // another class in the section's folder. Only a variant names its class, because the variants of one method may be
    // cases of several sub-folders; the variant is a $name of the JSON models.
    private static string? TestProblem(string test, string headingClass)
    {
        var cell = TestCell().Match(test);
        if (!cell.Success)
        {
            return $"the Test cell `{test}` is none of `<Method>`, `<Method>(<variant>)` and `<Class>.<Method>(<variant>)`.";
        }

        if (!cell.Groups["variant"].Success)
        {
            return cell.Groups["class"].Success
                ? $"the Test cell `{test}` names the class {cell.Groups["class"].Value} without a variant; a plain test is a method of the heading's class {headingClass} (`{cell.Groups["method"].Value}`), and only a variant names its class (`<Class>.<Method>(<variant>)`)."
                : null;
        }

        var variant = cell.Groups["variant"].Value;
        return VariantName().IsMatch(variant) && variant.Length <= MaxVariantLength
            ? null
            : $"the variant `{variant}` of the Test cell `{test}` is no $name of the JSON models (lowercase words joined by hyphens, ^[a-z0-9]+(-[a-z0-9]+)*$, at most {MaxVariantLength} characters).";
    }

    // The cells of a table row; a | inside backticks belongs to its cell ("`-k|--credential-kind`").
    private static List<string> Cells(string line)
    {
        var cells = new List<string>();
        var current = new StringBuilder();
        var inCode = false;
        var body = line.Trim();
        body = body.Substring(1, body.Length - (body.EndsWith('|') ? 2 : 1));
        foreach (var character in body)
        {
            if (character == '`')
            {
                inCode = !inCode;
            }

            if (character == '|' && !inCode)
            {
                cells.Add(current.ToString().Trim());
                current.Clear();
                continue;
            }

            current.Append(character);
        }

        cells.Add(current.ToString().Trim());
        return cells;
    }

    [GeneratedRegex(@"^\|\s*\[(?<name>[^\]]+)\]\(#[^)]*\)\s*\|\s*`(?<folder>Tests/[^`]+)`\s*\|\s*(?<count>\d+)\s*\|\s*$")]
    private static partial Regex SectionRow();

    [GeneratedRegex(@"^###\s+(?<title>.+?)\s+\(`(?<class>[A-Za-z_][A-Za-z0-9_]*)`\)\s*$")]
    private static partial Regex ClassHeading();

    [GeneratedRegex(@"^\|\s*(?:[A-Z]+-[A-Z]+-\d+|\[[A-Z]+-[A-Z]+-\d+\]\([^()\s]+\))\s*\|")]
    private static partial Regex CaseRow();

    // A reference that links its case file.
    [GeneratedRegex(@"^\[(?<reference>[A-Z]+-[A-Z]+-\d+)\]\((?<link>[^()\s]+)\)$")]
    private static partial Regex LinkedReference();

    [GeneratedRegex(@"`([^`]+)`")]
    private static partial Regex BacktickedToken();

    [GeneratedRegex(@"^(?:(?<class>[A-Za-z_][A-Za-z0-9_]*)\.)?(?<method>[A-Za-z_][A-Za-z0-9_]*)(?:\((?<variant>[^()]*)\))?$")]
    private static partial Regex TestCell();

    // The $name of a variant (ScenarioModels).
    [GeneratedRegex(@"^[a-z0-9]+(-[a-z0-9]+)*$")]
    private static partial Regex VariantName();
}
