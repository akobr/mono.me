using System.Globalization;
using System.Net;
using System.Text;

namespace _42.Testing.UI.Automation.Runtime.Models.Diff;

// The changed tests of an output diff report as Markdown for a pull request's description or a job summary: one
// <details> per test, headed by the test, its variant, its case, its layout and its count of changes, then its base and
// each change with its step, its observation and its path, and a diff block of its lines (LineDiff, 3 lines of
// context). Every name from a test or a product is in a code span, or HTML-encoded inside <summary>, because GitHub hides
// <rst> elsewhere; a fence or a code span is longer than any run of backticks in it. Bounded: a change shows at most 40
// lines and a test at most 20 changes, each followed by "… and n more"; the whole text keeps under 40,000 characters,
// below GitHub's 65,536, because the description also has the table, the gaps of the reviews and the author's text. The
// tests that no longer fit are one line each with their count of changes, and after that a last line with their number.
// A report without a changed test is one line that says so.
public static class OutputDiffMarkdown
{
    public const int MaxCharacters = 40_000;

    public const int MaxChanges = 20;

    public const int MaxLines = 40;

    public const string NoChange = "No test's output changed.";

    // Room for the last line, "… and n more tests changed.".
    private const int LastLineRoom = 64;

    public static string Render(OutputDiffReport report)
    {
        return Render(report, MaxCharacters);
    }

    internal static string Render(OutputDiffReport report, int maxCharacters)
    {
        ArgumentNullException.ThrowIfNull(report);

        var changed = report.Tests.Where(entry => entry.Status == OutputDiffStatus.Changed && entry.Diff is { Same: false }).ToList();
        if (changed.Count == 0)
        {
            return NoChange + "\n";
        }

        var text = new StringBuilder();
        var index = 0;
        for (; index < changed.Count; index++)
        {
            var block = Block(changed[index]);
            if (text.Length + block.Length + LastLineRoom > maxCharacters)
            {
                break;
            }

            text.Append(block);
        }

        // A block ends with a blank line, so the list and the last line need none before them.
        var listed = false;
        for (; index < changed.Count; index++)
        {
            var line = $"- {Code(changed[index].Test)}{Facts(changed[index], html: false)}\n";
            if (text.Length + line.Length + LastLineRoom > maxCharacters)
            {
                break;
            }

            text.Append(line);
            listed = true;
        }

        if (index < changed.Count)
        {
            var rest = changed.Count - index;
            text.Append(CultureInfo.InvariantCulture, $"{(listed ? "\n" : string.Empty)}… and {rest} more {(rest == 1 ? "test" : "tests")} changed.\n");
        }

        return text.ToString();
    }

    // A code span of the text: a delimiter longer than its longest run of backticks, and a space inside it when the text
    // starts or ends with a backtick; a space for an empty text.
    internal static string Code(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        if (text.Length == 0)
        {
            return "` `";
        }

        var delimiter = new string('`', LongestRun(text) + 1);
        var pad = text.StartsWith('`') || text.EndsWith('`') ? " " : string.Empty;
        return $"{delimiter}{pad}{text}{pad}{delimiter}";
    }

    // A fence for the lines: at least three backticks, and longer than any run of backticks in them.
    internal static string Fence(IEnumerable<string> lines)
    {
        return new string('`', Math.Max(3, lines.Select(LongestRun).DefaultIfEmpty().Max() + 1));
    }

    private static string Block(OutputDiffEntry entry)
    {
        var changes = entry.Diff!.Changes;
        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"<details><summary><code>{WebUtility.HtmlEncode(entry.Test)}</code>{Facts(entry, html: true)}</summary>\n\n");
        if (entry.Base is not null)
        {
            text.Append(CultureInfo.InvariantCulture, $"Compared with {Code(entry.Base)}{(entry.Note is null ? string.Empty : $"; {entry.Note}")}.\n\n");
        }

        foreach (var change in changes.Take(MaxChanges))
        {
            text.Append(Heading(change)).Append("\n\n");
            var lines = LineDiff.Of(change.Before, change.After);
            if (lines.Count == 0)
            {
                continue;
            }

            var shown = lines.Take(MaxLines).ToList();
            var fence = Fence(shown);
            text.Append(fence).Append("diff\n");
            foreach (var line in shown)
            {
                text.Append(line).Append('\n');
            }

            text.Append(fence).Append("\n\n");
            if (lines.Count > MaxLines)
            {
                text.Append(CultureInfo.InvariantCulture, $"… and {lines.Count - MaxLines} more {(lines.Count - MaxLines == 1 ? "line" : "lines")}.\n\n");
            }
        }

        if (changes.Count > MaxChanges)
        {
            var rest = changes.Count - MaxChanges;
            text.Append(CultureInfo.InvariantCulture, $"… and {rest} more {(rest == 1 ? "change" : "changes")}.\n\n");
        }

        text.Append("</details>\n\n");
        return text.ToString();
    }

    // " (annotation) · case 489 · phone · 1 change": HTML-encoded inside <summary>, else as Markdown text with code spans.
    private static string Facts(OutputDiffEntry entry, bool html)
    {
        string Name(string value) => html ? WebUtility.HtmlEncode(value) : Code(value);

        var count = entry.Diff?.Changes.Count ?? 0;
        var text = new StringBuilder();
        if (entry.Variant is not null)
        {
            text.Append(CultureInfo.InvariantCulture, $" ({Name(entry.Variant)})");
        }

        if (entry.Case is not null)
        {
            text.Append(CultureInfo.InvariantCulture, $" · case {Name(entry.Case)}");
        }

        if (entry.Layout is not null)
        {
            text.Append(CultureInfo.InvariantCulture, $" · {Name(entry.Layout)}");
        }

        text.Append(CultureInfo.InvariantCulture, $" · {count} {(count == 1 ? "change" : "changes")}");
        return text.ToString();
    }

    // "**Step 2** · `sform story set <rst>` · `$.stdout`": the step bold (in a code span when it is a test's title), the
    // observation (its old name first when it was renamed), the path, and "added" or "removed" for a whole one.
    private static string Heading(OutputChange change)
    {
        var parts = new List<string> { $"**{(IsPlain(change.Step) ? change.Step : Code(change.Step))}**" };
        if (change.Observation is not null)
        {
            parts.Add(change.PreviousObservation is null ? Code(change.Observation) : $"{Code(change.PreviousObservation)} → {Code(change.Observation)}");
        }

        if (change.Path is not null)
        {
            parts.Add(Code(change.Path));
        }

        if (change.Kind != OutputChangeKind.Changed)
        {
            parts.Add(change.Kind == OutputChangeKind.Added ? "added" : "removed");
        }

        return string.Join(" · ", parts);
    }

    // A label the library writes itself, "Step 2 #2" or "Preparation", which Markdown shows as it is.
    private static bool IsPlain(string label)
    {
        return label.All(character => char.IsAsciiLetterOrDigit(character) || character is ' ' or '#');
    }

    private static int LongestRun(string text)
    {
        var longest = 0;
        var run = 0;
        foreach (var character in text)
        {
            run = character == '`' ? run + 1 : 0;
            longest = Math.Max(longest, run);
        }

        return longest;
    }
}
