using System.Globalization;
using System.Net;
using System.Text;

namespace _42.Testing.UI.Automation.Runtime.Models.Diff;

// An output diff report as Markdown for a pull request's description or a job summary. The first line counts its
// outputs, one per test, variant, case and layout: compared (same, changed), new, and not compared, and the outputs left
// out because their test did not pass; "No test's output changed." ends it only when each one was compared and is the
// same, so a run without a base, without a key or with a failed test never reads as a run without a change. Then, when
// there are any, the outputs that were not compared with the reason, the new ones with a note (the case has recordings,
// but none is a base; or the test links no case), and the compared ones with a note, also those that are the same, because
// a doubt about the base, or a file of either side that could not be read, is a doubt about that answer. A new output
// without a note is a count only.
//
// Then the changed tests: one <details> per test, headed by the test, its variant, its case, its layout and its count of
// changes, then its base and one entry per difference that counts: its step with the later steps that have it again or
// nearly, its observation and its path, and a diff block of its lines with their context. The differences that do not
// count are one line with their number, and so are the observations with lines behind a cut that no entry tells. A test
// with nothing else than those is the same and is not told. Every name from a test or a product is in a code span, or
// HTML-encoded inside <summary>, because GitHub hides <rst> elsewhere; a fence or a code span is longer than any run of
// backticks in it.
//
// Bounded: a change shows at most 40 lines, a test at most 20 changes and a list of notes at most 20 outputs, each
// followed by "… and n more"; the whole text keeps under 40,000 characters, below GitHub's 65,536, because the
// description also has the table, the gaps of the reviews and the author's text, and the notes take at most half of it.
// The changed tests that no longer fit are one line each with their count of changes, and after that a last line with
// their number.
public static class OutputDiffMarkdown
{
    public const int MaxCharacters = 40_000;

    public const int MaxChanges = 20;

    public const int MaxLines = 40;

    // The outputs a list of notes shows, and the characters of one note.
    public const int MaxNotes = 20;

    public const int MaxNoteCharacters = 300;

    public const string NoChange = "No test's output changed.";

    // What an entry and the line of the cuts say of an observation that the recording cut.
    private const string BehindTheCut = "lines behind the cut are not compared";

    // The cut observations that the line of the cuts names.
    private const int MaxCuts = 10;

    // The least numbers in a row that are told as a range, "3 to 5".
    private const int MinRange = 3;

    // Room for the last line, "… and n more tests changed.", of the text or of a list.
    private const int LastLineRoom = 64;

    public static string Render(OutputDiffReport report)
    {
        return Render(report, MaxCharacters);
    }

    internal static string Render(OutputDiffReport report, int maxCharacters)
    {
        ArgumentNullException.ThrowIfNull(report);

        var text = new StringBuilder();
        text.Append(Counts(report.Tests, report.LeftOut)).Append('\n');

        var unread = report.Tests.Where(entry => entry.Status == OutputDiffStatus.Unread).ToList();
        AppendNotes(text, "Not compared:", unread, maxCharacters / 2);

        var unbased = report.Tests.Where(entry => entry is { Status: OutputDiffStatus.New, Note: not null }).ToList();
        AppendNotes(text, "New, with a note:", unbased, maxCharacters / 2);

        var noted = report.Tests.Where(entry => entry is { Status: OutputDiffStatus.Same or OutputDiffStatus.Changed, Note: not null }).ToList();
        AppendNotes(text, noted.Count == 1 ? "1 compared output has a note:" : string.Create(CultureInfo.InvariantCulture, $"{noted.Count} compared outputs have a note:"), noted, maxCharacters / 2);

        var changed = report.Tests.Where(entry => entry.Status == OutputDiffStatus.Changed && entry.Diff is { Same: false }).ToList();
        if (changed.Count == 0)
        {
            return text.ToString();
        }

        // A test that does not fit is one line, which the tests after it leave room for.
        text.Append('\n');
        var lines = new List<string>();
        foreach (var entry in changed)
        {
            var block = Block(entry);
            if (text.Length + block.Length + lines.Sum(line => line.Length) + LastLineRoom > maxCharacters)
            {
                lines.Add($"- {Code(entry.Test)}{Place(entry, html: false)} · {ChangeCount(entry)}\n");
            }
            else
            {
                text.Append(block);
            }
        }

        // A block ends with a blank line, so the list and the last line need none before them.
        var listed = 0;
        foreach (var line in lines.TakeWhile(line => text.Length + line.Length + LastLineRoom <= maxCharacters))
        {
            text.Append(line);
            listed++;
        }

        if (listed < lines.Count)
        {
            var rest = lines.Count - listed;
            text.Append(CultureInfo.InvariantCulture, $"{(listed > 0 ? "\n" : string.Empty)}… and {rest} more {(rest == 1 ? "test" : "tests")} changed.\n");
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

    // A note on one line of Markdown, at most MaxNoteCharacters of it: as it is when it has only the letters, digits and
    // marks of a plain sentence, as the report's own notes have, else in a code span, since the message of an exception
    // may hold anything (a line break, a tag, an @name).
    internal static string Note(string note)
    {
        ArgumentNullException.ThrowIfNull(note);

        var line = string.Join(' ', note.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (line.Length > MaxNoteCharacters)
        {
            // Not between the two halves of a surrogate pair.
            line = line[..(char.IsHighSurrogate(line[MaxNoteCharacters - 1]) ? MaxNoteCharacters - 1 : MaxNoteCharacters)] + "…";
        }

        return line.All(character => char.IsAsciiLetterOrDigit(character) || character is ' ' or '-' or '.' or ',' or ':' or ';' or '(' or ')' or '\'' or '…')
            ? line
            : Code(line);
    }

    // A fence for the lines: at least three backticks, and longer than any run of backticks in them.
    internal static string Fence(IEnumerable<string> lines)
    {
        return new string('`', Math.Max(3, lines.Select(LongestRun).DefaultIfEmpty().Max() + 1));
    }

    // "12 outputs compared: 10 same, 2 changed. 3 new (no base), 1 not compared, 2 left out (test did not pass).": a count
    // of zero is left out, but not that of the compared ones.
    private static string Counts(IReadOnlyList<OutputDiffEntry> outputs, int leftOut)
    {
        if (outputs.Count == 0 && leftOut == 0)
        {
            return "There was no output to compare.";
        }

        var same = outputs.Count(entry => entry.Status == OutputDiffStatus.Same);
        var changed = outputs.Count(entry => entry.Status == OutputDiffStatus.Changed);
        var compared = same + changed;
        var results = Join((same, "same"), (changed, "changed"));
        var others = Join(
            (outputs.Count(entry => entry.Status == OutputDiffStatus.New), "new (no base)"),
            (outputs.Count(entry => entry.Status == OutputDiffStatus.Unread), "not compared"),
            (leftOut, "left out (test did not pass)"));

        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"{compared} {(compared == 1 ? "output" : "outputs")} compared{(compared == 0 ? string.Empty : $": {results}")}.");
        if (others.Length > 0)
        {
            text.Append(CultureInfo.InvariantCulture, $" {others}.");
        }
        else if (changed == 0)
        {
            text.Append(' ').Append(NoChange);
        }

        return text.ToString();
    }

    private static string Join(params (int Count, string Name)[] parts)
    {
        return string.Join(", ", parts.Where(part => part.Count > 0).Select(part => string.Create(CultureInfo.InvariantCulture, $"{part.Count} {part.Name}")));
    }

    // The outputs under the heading, one line each with its result and its note, after a blank line; nothing without one.
    // At most MaxNotes, and none that makes the text longer than the limit, then the number of the others.
    private static void AppendNotes(StringBuilder text, string heading, IReadOnlyList<OutputDiffEntry> outputs, int limit)
    {
        if (outputs.Count == 0)
        {
            return;
        }

        text.Append(CultureInfo.InvariantCulture, $"\n{heading}\n\n");
        var shown = 0;
        foreach (var entry in outputs.Take(MaxNotes))
        {
            var result = entry.Status switch
            {
                OutputDiffStatus.Same => $" · same as {Code(entry.Base ?? string.Empty)}",
                OutputDiffStatus.Changed => $" · {ChangeCount(entry)} against {Code(entry.Base ?? string.Empty)}",
                _ => string.Empty,
            };
            var line = $"- {Code(entry.Test)}{Place(entry, html: false)}{result}{(entry.Note is null ? string.Empty : $": {Note(entry.Note)}")}\n";
            if (text.Length + line.Length + LastLineRoom > limit)
            {
                break;
            }

            text.Append(line);
            shown++;
        }

        if (shown < outputs.Count)
        {
            text.Append(CultureInfo.InvariantCulture, $"- … and {outputs.Count - shown} more.\n");
        }
    }

    private static string Block(OutputDiffEntry entry)
    {
        var changes = entry.Diff!.Changes.Where(change => change.Counts).ToList();
        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"<details><summary><code>{WebUtility.HtmlEncode(entry.Test)}</code>{Place(entry, html: true)} · {ChangeCount(entry)}</summary>\n\n");
        if (entry.Base is not null)
        {
            text.Append(CultureInfo.InvariantCulture, $"Compared with {Code(entry.Base)}{(entry.Note is null ? string.Empty : $"; {Note(entry.Note)}")}.\n\n");
        }

        foreach (var change in changes.Take(MaxChanges))
        {
            text.Append(Heading(change)).Append("\n\n");
            var lines = Lines(change);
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

        foreach (var line in new[] { Uncounted(entry.Diff.Changes), Cuts(entry.Diff.Cuts, changes.Take(MaxChanges)) }.OfType<string>())
        {
            text.Append(line).Append("\n\n");
        }

        text.Append("</details>\n\n");
        return text.ToString();
    }

    // " (annotation) · case 489 · phone": HTML-encoded inside <summary>, else as Markdown text with code spans.
    private static string Place(OutputDiffEntry entry, bool html)
    {
        string Name(string value) => html ? WebUtility.HtmlEncode(value) : Code(value);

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

        return text.ToString();
    }

    // "1 change", "3 changes".
    private static string ChangeCount(OutputDiffEntry entry)
    {
        var count = entry.Diff?.Count ?? 0;
        return string.Create(CultureInfo.InvariantCulture, $"{count} {(count == 1 ? "change" : "changes")}");
    }

    // The lines of a change in a diff block, with their context; none for one whose heading has it all.
    private static IReadOnlyList<string> Lines(OutputChange change)
    {
        if (change.Kind is OutputChangeKind.AnotherPage or OutputChangeKind.Renamed)
        {
            return [];
        }

        return
        [
            .. change.LinesBefore.Select(line => $"  {line}"),
            .. change.Removed.Select(line => $"- {line}"),
            .. change.Added.Select(line => $"+ {line}"),
            .. change.LinesAfter.Select(line => $"  {line}"),
        ];
    }

    // "**Step 1**, also in steps 3 to 7, nearly so in step 8 · `page` · `$.aria`": the step bold (in a code span when it is
    // a test's title) with the later steps that have the change, the observation (its old name first when it was renamed),
    // the path, and what the change is when its lines do not say it.
    private static string Heading(OutputChange change)
    {
        var steps = new StringBuilder($"**{Name(change.Step)}**");
        if (change.AlsoIn.Count > 0)
        {
            steps.Append(CultureInfo.InvariantCulture, $", also in {Steps(change.AlsoIn)}");
        }

        if (change.NearlyIn.Count > 0)
        {
            steps.Append(CultureInfo.InvariantCulture, $", nearly so in {Steps(change.NearlyIn)}");
        }

        var parts = new List<string> { steps.ToString() };
        if (change.Kind == OutputChangeKind.AnotherPage)
        {
            parts.Add($"Another page: {Code(string.Concat(change.Removed))} → {Code(string.Concat(change.Added))}");
            return string.Join(" · ", parts);
        }

        if (change.Observation is not null)
        {
            parts.Add(change.PreviousObservation is null ? Code(change.Observation) : $"{Code(change.PreviousObservation)} → {Code(change.Observation)}");
        }

        if (change.Path is not null)
        {
            parts.Add(Code(change.Path));
        }

        if (MeaningOf(change) is { } meaning)
        {
            parts.Add(meaning);
        }

        if (change.Cut)
        {
            parts.Add(BehindTheCut);
        }

        return string.Join(" · ", parts);
    }

    private static string? MeaningOf(OutputChange change)
    {
        // A step without a number is named by its title, which is not told twice.
        var title = change.Step.CaseStep is null ? string.Empty : $": {Code(change.Step.Title)}";
        return change.Kind switch
        {
            OutputChangeKind.Added => "added",
            OutputChangeKind.Removed => "removed",
            OutputChangeKind.AnotherKind => "another kind",
            OutputChangeKind.Renamed when change.Why != OutputChangeReason.Name => "renamed, with the same output",
            OutputChangeKind.StepAdded => $"step added{title}",
            OutputChangeKind.StepRemoved => $"step removed{title}",
            OutputChangeKind.StepMoved => $"step moved, it was {Name(change.PreviousStep!)}{title}",
            OutputChangeKind.StepReplaced => $"step replaced: {Code(change.PreviousStep!.Title)} → {Code(change.Step.Title)}",
            _ => change.Why == OutputChangeReason.Name ? "other generated names" : null,
        };
    }

    // "Not counted: 2 in toasts, 1 only in another order, 1 step that was not reached."; null when every change counts.
    private static string? Uncounted(IReadOnlyList<OutputChange> changes)
    {
        var rest = changes.Where(change => !change.Counts).ToList();
        var steps = rest.Count(change => change.Kind == OutputChangeKind.StepNotReached);
        var toasts = rest.Count(change => change.Toast);
        var text = Join(
            (toasts, "in toasts"),
            (rest.Count - steps - toasts, "only in another order"),
            (steps, steps == 1 ? "step that was not reached" : "steps that were not reached"));
        return text.Length == 0 ? null : $"Not counted: {text}.";
    }

    // The cut observations that none of the shown changes tells; null without one.
    private static string? Cuts(IReadOnlyList<OutputCut> cuts, IEnumerable<OutputChange> shown)
    {
        var told = shown.Where(change => change.Cut).Select(change => new OutputCut(change.Step, change.Observation!)).ToHashSet();
        var rest = cuts.Where(cut => !told.Contains(cut)).GroupBy(cut => cut.Observation, StringComparer.Ordinal).ToList();
        if (rest.Count == 0)
        {
            return null;
        }

        var names = rest.Take(MaxCuts).Select(group => $"{Code(group.Key)} in {Steps([.. group.Select(cut => cut.Step)])}").ToList();
        if (rest.Count > MaxCuts)
        {
            names.Add(string.Create(CultureInfo.InvariantCulture, $"{rest.Count - MaxCuts} more"));
        }

        return $"Cut by the recording, {BehindTheCut}: {Enumerate(names)}.";
    }

    // "step 3", "steps 3 to 7 and 9", "steps 3 and 5, `Step 2 #2` and `Open <org>`": the numbers of the case first, three and
    // more in a row as a range, then the steps without one of their own.
    private static string Steps(IReadOnlyList<OutputChangeStep> steps)
    {
        static bool IsNumbered(OutputChangeStep step) => step is { Index: > 0, CaseStep: not null, Occurrence: 1 };

        var numbers = steps.Where(IsNumbered).Select(step => step.CaseStep!.Value).Order().ToList();
        var ranges = new List<string>();
        for (var from = 0; from < numbers.Count;)
        {
            var to = from;
            while (to + 1 < numbers.Count && numbers[to + 1] == numbers[to] + 1)
            {
                to++;
            }

            ranges.AddRange(to - from + 1 >= MinRange
                ? [string.Create(CultureInfo.InvariantCulture, $"{numbers[from]} to {numbers[to]}")]
                : numbers[from..(to + 1)].Select(number => number.ToString(CultureInfo.InvariantCulture)));
            from = to + 1;
        }

        var names = steps.Where(step => !IsNumbered(step)).Select(Name).ToList();
        if (ranges.Count > 0)
        {
            names.Insert(0, $"{(numbers.Count == 1 ? "step" : "steps")} {Enumerate(ranges)}");
        }

        return Enumerate(names);
    }

    // "a", "a and b", "a, b and c".
    private static string Enumerate(IReadOnlyList<string> items)
    {
        return items.Count < 2 ? string.Concat(items) : $"{string.Join(", ", items.SkipLast(1))} and {items[^1]}";
    }

    // The label of a step: as it is when it is only words and numbers, "Step 2" or "Preparation", else in a code span, such
    // as a test's title, or `Step 2 #2`, whose #2 is a link to an issue in a pull request.
    private static string Name(OutputChangeStep step)
    {
        return step.Label.Length > 0 && step.Label.All(character => char.IsAsciiLetterOrDigit(character) || character is ' ') ? step.Label : Code(step.Label);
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
