using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using _42.Testing.UI.Automation;
using _42.Testing.UI.Automation.Reporting.Repository;

namespace _42.Platform.Cli.AutomationTests.Coverage;

// A case file of repository mode written from a row of the catalogue and its Testiny case as markdown (TestinyCaseExport):
//   - the front matter from the row: id (the reference), title, priority, test, links: { testiny: <id> }, role, modes and
//     covers, in that order;
//   - ## Preconditions: the Testiny precondition without the lines that are the row's columns (Preconditions): its
//     leading reference line (**Reference** … · **Role** … · **Mode** …), its **Covers** line and its Automated: line;
//   - ## Steps: each step's action after its number, and its expected result as an indented "Expected:" line under it.
//     The paragraphs of a cell are lines of the step, so the action and the expected result stay one paragraph each
//     (the parser joins their lines with a space).
// Check reads the text back with the repository's parser and compares it with the row and the Testiny case.
public static partial class CaseFileExport
{
    private const string ReferenceLine = "**Reference**";
    private const string CoversLine = "**Covers**";
    private const string AutomatedLine = "Automated:";

    // The section of the catalogue by its name or its folder below Tests/ ("Schemas", "SignIn"), without regard to case.
    public static CatalogueSection? FindSection(Catalogue catalogue, string? name)
    {
        ArgumentNullException.ThrowIfNull(catalogue);

        var trimmed = name?.Trim();
        return string.IsNullOrEmpty(trimmed)
            ? null
            : catalogue.Sections.FirstOrDefault(section => string.Equals(section.Name, trimmed, StringComparison.OrdinalIgnoreCase) || string.Equals(section.FolderName, trimmed, StringComparison.OrdinalIgnoreCase));
    }

    // The precondition of the case file: the blocks of the Testiny precondition (separated by blank lines) without the
    // reference line, the Covers line and the Automated line, which the front matter has from the row; null when nothing
    // is left. Where one of them differs from the row, Testiny's copy of the column is stale: it is left out too, and
    // notes says what it says.
    public static string? Preconditions(CatalogueCase row, string? precondition, ICollection<string> notes)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(notes);

        if (string.IsNullOrWhiteSpace(precondition))
        {
            return null;
        }

        var kept = new List<string>();
        var blocks = BlankLines().Split(precondition.ReplaceLineEndings("\n").Trim()).Select(block => block.Trim()).Where(block => block.Length > 0).ToList();
        for (var index = 0; index < blocks.Count; index++)
        {
            var block = blocks[index];
            if (index == 0 && block.StartsWith(ReferenceLine, StringComparison.Ordinal))
            {
                NoteReference(row, block, notes);
            }
            else if (block.StartsWith(CoversLine, StringComparison.Ordinal))
            {
                var covers = CodeSpans(block);
                if (!covers.SequenceEqual(row.Covers, StringComparer.Ordinal))
                {
                    notes.Add($"the Testiny Covers line lists {string.Join(", ", covers)}; the row (and the file) {string.Join(", ", row.Covers)}.");
                }
            }
            else if (block.StartsWith(AutomatedLine, StringComparison.Ordinal))
            {
                var tests = CodeSpans(block);
                if (tests is not [{ } test] || !string.Equals(test, row.CaseFileTest, StringComparison.Ordinal))
                {
                    notes.Add($"the Testiny Automated line names {string.Join(", ", tests)}; the row's (and the file's) test is {row.CaseFileTest}.");
                }
            }
            else
            {
                kept.Add(block);
            }
        }

        return kept.Count == 0 ? null : string.Join("\n\n", kept);
    }

    // The case file's text, with '\n' line ends.
    public static string Render(CatalogueCase row, string? preconditions, IReadOnlyList<TestCaseStep> steps)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(steps);

        var builder = new StringBuilder();
        builder.Append("---\n");
        builder.Append("id: ").Append(Scalar(row.Reference)).Append('\n');
        builder.Append("title: ").Append(Quoted(row.Title)).Append('\n');
        builder.Append("priority: ").Append(Scalar(row.Priority)).Append('\n');
        builder.Append("test: ").Append(Scalar(row.CaseFileTest)).Append('\n');
        if (!row.HasNoTestiny)
        {
            builder.Append("links:\n");
            builder.Append("  ").Append(CatalogueCaseFiles.TestinySystem).Append(": ").Append(Scalar(row.Testiny)).Append('\n');
        }

        builder.Append("role: ").Append(Scalar(row.Role)).Append('\n');
        builder.Append("modes: ").Append(Flow(row.Modes)).Append('\n');
        builder.Append("covers: ").Append(Flow(row.Covers)).Append('\n');
        builder.Append("---\n");

        if (!string.IsNullOrWhiteSpace(preconditions))
        {
            builder.Append("\n## ").Append(RepositoryCaseParser.PreconditionsHeading).Append("\n\n");
            foreach (var line in preconditions.ReplaceLineEndings("\n").Trim().Split('\n'))
            {
                builder.Append(BodyLine(line.TrimEnd())).Append('\n');
            }
        }

        builder.Append("\n## ").Append(RepositoryCaseParser.StepsHeading).Append("\n\n");
        foreach (var step in steps)
        {
            var marker = $"{step.Number.ToString(CultureInfo.InvariantCulture)}. ";
            var indent = new string(' ', marker.Length);
            var action = Lines(step.Action);
            builder.Append(marker).Append(action.Count == 0 ? string.Empty : action[0]).Append('\n');
            foreach (var line in action.Skip(1))
            {
                builder.Append(indent).Append(line).Append('\n');
            }

            var expected = Lines(step.ExpectedResult);
            if (expected.Count > 0)
            {
                builder.Append(indent).Append(RepositoryCaseParser.ExpectedPrefix).Append(' ').Append(expected[0]).Append('\n');
                foreach (var line in expected.Skip(1))
                {
                    builder.Append(indent).Append(line).Append('\n');
                }
            }
        }

        return builder.ToString();
    }

    // What is wrong with a rendered case file: its parse problems, its differences from the row (CatalogueCaseFiles), and
    // its preconditions or steps where they are not what was rendered (each step's lines joined by a space, as the
    // parser reads them).
    public static IReadOnlyList<string> Check(CatalogueCase row, string text, string? preconditions, IReadOnlyList<TestCaseStep> steps)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(steps);

        var file = RepositoryCaseParser.Parse(text, row.CaseFilePath);
        var problems = new List<string>(file.Problems.Select(problem => problem.ToString()));
        if (file.Case is not { } parsed)
        {
            return problems;
        }

        problems.AddRange(CatalogueCaseFiles.Compare(row, parsed));
        var expectedPreconditions = string.IsNullOrWhiteSpace(preconditions) ? null : string.Join('\n', preconditions.ReplaceLineEndings("\n").Trim().Split('\n').Select(line => BodyLine(line.TrimEnd())));
        if (!string.Equals(parsed.Preconditions, expectedPreconditions, StringComparison.Ordinal))
        {
            problems.Add($"the preconditions read back are '{parsed.Preconditions}', not '{expectedPreconditions}'.");
        }

        var expectedSteps = steps
            .Select(step => new TestCaseStep(step.Number, string.Join(' ', Lines(step.Action)), Lines(step.ExpectedResult) is { Count: > 0 } lines ? string.Join(' ', lines) : null))
            .ToList();
        if (!parsed.Steps.SequenceEqual(expectedSteps))
        {
            problems.Add($"the steps read back differ from the Testiny case's: {string.Join(" | ", parsed.Steps)} instead of {string.Join(" | ", expectedSteps)}.");
        }

        return problems;
    }

    // A scalar of the front matter: plain when YAML reads it as written, else double-quoted.
    public static string Scalar(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return PlainScalar().IsMatch(value) && !IsNullLike(value) ? value : Quoted(value);
    }

    // A flow sequence of the front matter, e.g. [restore, arg0, --version, -f, --force]; an item that a flow sequence would
    // not read as written (a ',', a ':', brackets, a space) is double-quoted.
    public static string Flow(IEnumerable<string> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        return $"[{string.Join(", ", items.Select(item => PlainFlowItem().IsMatch(item) && !IsNullLike(item) ? item : Quoted(item)))}]";
    }

    // A YAML double-quoted scalar: '\' and '"' escaped, and the control characters as \uXXXX.
    public static string Quoted(string value)
    {
        ArgumentNullException.ThrowIfNull(value);

        var builder = new StringBuilder(value.Length + 2).Append('"');
        foreach (var character in value)
        {
            _ = character switch
            {
                '\\' => builder.Append("\\\\"),
                '"' => builder.Append("\\\""),
                _ when char.IsControl(character) => builder.Append("\\u").Append(((int)character).ToString("x4", CultureInfo.InvariantCulture)),
                _ => builder.Append(character),
            };
        }

        return builder.Append('"').ToString();
    }

    // The code spans of a markdown text, e.g. the tokens of "**Covers** `restore`, `-f`".
    private static List<string> CodeSpans(string text)
    {
        return [.. CodeSpan().Matches(text).Select(match => match.Groups["code"].Value.Trim())];
    }

    // The reference line of the precondition against the row: the reference, the role, and the modes (U alone is no
    // mode in the catalogue).
    private static void NoteReference(CatalogueCase row, string block, ICollection<string> notes)
    {
        var reference = CodeSpans(block).FirstOrDefault();
        if (!string.Equals(reference, row.Reference, StringComparison.Ordinal))
        {
            notes.Add($"the Testiny reference line names {reference ?? "no reference"}, the row is {row.Reference}.");
        }

        var role = RoleOfLine().Match(block) is { Success: true } roleMatch ? roleMatch.Groups["role"].Value.Trim() : null;
        if (!string.Equals(role, row.Role, StringComparison.Ordinal))
        {
            notes.Add($"the Testiny reference line says the role {role ?? "(none)"}, the row {row.Role}.");
        }

        var modes = ModeOfLine().Match(block) is { Success: true } modeMatch
            ? modeMatch.Groups["modes"].Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(mode => mode != "U").ToList()
            : [];
        if (!modes.SequenceEqual(row.Modes, StringComparer.Ordinal))
        {
            notes.Add($"the Testiny reference line says the modes {string.Join(", ", modes)}, the row {string.Join(", ", row.Modes)}.");
        }
    }

    // The lines of a cell's text, without empty ones.
    private static List<string> Lines(string? text)
    {
        return string.IsNullOrWhiteSpace(text) ? [] : [.. text.ReplaceLineEndings("\n").Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0)];
    }

    // A line of the preconditions that would be a heading of the case file is escaped.
    private static string BodyLine(string line)
    {
        return line.StartsWith('#') ? "\\" + line : line;
    }

    private static bool IsNullLike(string value)
    {
        return value is "" or "~" or "null" or "Null" or "NULL";
    }

    [GeneratedRegex(@"\n[ \t]*\n\s*", RegexOptions.CultureInvariant)]
    private static partial Regex BlankLines();

    [GeneratedRegex(@"(?<fence>`+)(?<code>.+?)\k<fence>", RegexOptions.CultureInvariant)]
    private static partial Regex CodeSpan();

    [GeneratedRegex(@"\*\*Role\*\*\s*(?<role>[^·]+)", RegexOptions.CultureInvariant)]
    private static partial Regex RoleOfLine();

    [GeneratedRegex(@"\*\*Mode\*\*\s*(?<modes>[^·]+)$", RegexOptions.CultureInvariant)]
    private static partial Regex ModeOfLine();

    // A plain scalar of a block mapping: letters, digits and . _ ( ) / = + -, starting with a letter or a digit.
    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._()/=+-]*$", RegexOptions.CultureInvariant)]
    private static partial Regex PlainScalar();

    // A plain item of a flow sequence: up to two leading '-', then a letter or a digit, letters, digits and . _ / = + -.
    [GeneratedRegex(@"^-{0,2}[A-Za-z0-9][A-Za-z0-9._/=+-]*$", RegexOptions.CultureInvariant)]
    private static partial Regex PlainFlowItem();
}
