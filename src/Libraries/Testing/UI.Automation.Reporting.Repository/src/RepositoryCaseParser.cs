using System.Text.RegularExpressions;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlDotNet.RepresentationModel;

namespace _42.Testing.UI.Automation.Reporting.Repository;

// Reads a case file: YAML front matter between two lines ---, then markdown sections. The front matter is required, and
// so are its id (a case id that can name a recording set, RecordingSetName.IsCaseId) and title; priority and test are
// optional single values, and links an optional mapping of systems to an id or a list of ids (the aliases). Every
// other key is the suite's (RepositoryCase.Properties), and no value is a YAML alias (*name). The body's grammar is
// strict, so this hand-written reader is enough: ## Preconditions is optional, and its text is kept as it is
// written; ## Steps holds one ordered list at the start of the lines, numbered from 1 without gaps; an item's first
// paragraph (its marker line and the indented lines right after it) is the step's action, and an indented line
// Expected: … (with the indented lines right after it) is its expected result, which is optional. Other indented
// paragraphs of an item, and code fences in it, are notes. Text outside these two sections is a note for people and is
// ignored. Headings count at the start of a line only, and not inside a code fence. Every problem names the file and its
// line; a body with a problem leaves the case without steps.
public static partial class RepositoryCaseParser
{
    public const string PreconditionsHeading = "Preconditions";

    public const string StepsHeading = "Steps";

    public const string ExpectedPrefix = "Expected:";

    private const string FrontMatterLine = "---";

    private enum Section
    {
        Note,
        Preconditions,
        Steps,
    }

    private enum Paragraph
    {
        None,
        Action,
        Expected,
        Note,
    }

    // The keys of the front matter that the provider reads; every other key is the suite's.
    public static IReadOnlyList<string> ProviderKeys { get; } = ["id", "title", "priority", "test", "links"];

    // path: the file's path below the cases folder, '/'-separated, as the problems and the case name it.
    public static RepositoryCaseFile Parse(string text, string path)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(path);

        var problems = new List<RepositoryCaseProblem>();
        var lines = text.TrimStart('\uFEFF').ReplaceLineEndings("\n").Split('\n');
        if (lines[0].TrimEnd() != FrontMatterLine)
        {
            problems.Add(new RepositoryCaseProblem(path, 1, "the front matter is required: the file starts with a line ---, then the keys of the case (id, title, test, links, ...) in YAML, then a line ---."));
            return new RepositoryCaseFile(path, null, problems);
        }

        var close = Array.FindIndex(lines, 1, line => line.TrimEnd() is FrontMatterLine or "...");
        if (close < 0)
        {
            problems.Add(new RepositoryCaseProblem(path, 1, "the front matter has no closing line ---."));
            return new RepositoryCaseFile(path, null, problems);
        }

        var frontMatter = ReadFrontMatter(string.Join('\n', lines[1..close]), path, problems);
        var bodyStart = problems.Count;
        var (preconditions, steps) = ReadBody(lines, close + 1, path, problems);
        if (problems.Count > bodyStart)
        {
            // A body that does not parse gives no steps rather than some of them.
            steps = [];
        }

        var testCase = frontMatter is null
            ? null
            : new RepositoryCase(frontMatter.Id, frontMatter.Title, frontMatter.Priority, frontMatter.Test, frontMatter.Aliases, preconditions, steps, frontMatter.Properties, path);
        return new RepositoryCaseFile(path, testCase, problems);
    }

    // Null without a usable id and title; the problems name the lines of the file (the YAML starts on line 2).
    private static FrontMatter? ReadFrontMatter(string yaml, string path, List<RepositoryCaseProblem> problems)
    {
        YamlNode? root;
        try
        {
            if (FirstAlias(yaml) is { } alias)
            {
                problems.Add(new RepositoryCaseProblem(path, LineOf(alias.Start), $"the front matter uses the YAML alias *{alias.Value}; write the value itself, or quote one that starts with *."));
                return null;
            }

            var stream = new YamlStream();
            stream.Load(new StringReader(yaml));
            root = stream.Documents.Count == 0 ? null : stream.Documents[0].RootNode;
        }
        catch (YamlException exception)
        {
            problems.Add(new RepositoryCaseProblem(path, LineOf(exception.Start), $"the front matter is not valid YAML: {YamlMessage(exception)}"));
            return null;
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or FormatException)
        {
            // YamlDotNet gives up on some broken documents (e.g. an unclosed [) without a position.
            problems.Add(new RepositoryCaseProblem(path, 2, $"the front matter is not valid YAML: {exception.Message}"));
            return null;
        }

        if (root is null || (root is YamlScalarNode scalar && IsNull(scalar)))
        {
            problems.Add(new RepositoryCaseProblem(path, 1, "the front matter is empty; it needs at least id and title."));
            return null;
        }

        if (root is not YamlMappingNode mapping)
        {
            problems.Add(new RepositoryCaseProblem(path, LineOf(root.Start), $"the front matter is not a mapping of keys (key: value) but a {KindOf(root)}."));
            return null;
        }

        string? id = null;
        string? title = null;
        string? priority = null;
        string? test = null;
        var idLine = LineOf(mapping.Start);
        var aliases = new List<RepositoryCaseAlias>();
        var properties = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (keyNode, valueNode) in mapping.Children)
        {
            if (keyNode is not YamlScalarNode { Value: { Length: > 0 } key })
            {
                problems.Add(new RepositoryCaseProblem(path, LineOf(keyNode.Start), "a key of the front matter is not a name."));
                continue;
            }

            switch (key)
            {
                case "id":
                    id = Single(valueNode, key, path, problems);
                    idLine = LineOf(valueNode.Start);
                    break;

                case "title":
                    title = Single(valueNode, key, path, problems);
                    break;

                case "priority":
                    priority = Single(valueNode, key, path, problems);
                    break;

                case "test":
                    test = Single(valueNode, key, path, problems);
                    break;

                case "links":
                    ReadLinks(valueNode, path, aliases, problems);
                    break;

                default:
                    properties[key] = ValueOf(valueNode);
                    break;
            }
        }

        var usable = true;
        if (string.IsNullOrEmpty(id))
        {
            problems.Add(new RepositoryCaseProblem(path, idLine, "id is required: the case's reference, which names its file, e.g. id: SCH-TYP-06."));
            usable = false;
        }
        else if (!RecordingSetName.IsCaseId(id))
        {
            problems.Add(new RepositoryCaseProblem(path, idLine, $"the id '{id}' cannot name a case: letters, digits, '.', '_' and '-', starting and ending with a letter or a digit (it names the case's file, its folder of recordings and their names)."));
            usable = false;
        }

        if (string.IsNullOrEmpty(title))
        {
            problems.Add(new RepositoryCaseProblem(path, LineOf(mapping.Start), "title is required: what the case shows, in one line."));
            usable = false;
        }

        return usable ? new FrontMatter(id!, title!, priority, test, aliases, properties) : null;
    }

    // The first alias (*name) of the front matter: none is taken, since one inside the node it names (&t [*t]) is a node
    // without an end, and nested ones grow without a bound.
    private static AnchorAlias? FirstAlias(string yaml)
    {
        var parser = new Parser(new StringReader(yaml));
        while (parser.MoveNext())
        {
            if (parser.Current is AnchorAlias alias)
            {
                return alias;
            }
        }

        return null;
    }

    // links: { testiny: 491 }, or a list of ids per system.
    private static void ReadLinks(YamlNode node, string path, List<RepositoryCaseAlias> aliases, List<RepositoryCaseProblem> problems)
    {
        if (node is YamlScalarNode scalar && IsNull(scalar))
        {
            return;
        }

        if (node is not YamlMappingNode mapping)
        {
            problems.Add(new RepositoryCaseProblem(path, LineOf(node.Start), $"links must be a mapping of systems to the case's ids in them, e.g. links: {{ testiny: 491 }}; it is a {KindOf(node)}."));
            return;
        }

        foreach (var (keyNode, valueNode) in mapping.Children)
        {
            if (keyNode is not YamlScalarNode { Value: { } system } || system.Trim().Length == 0)
            {
                problems.Add(new RepositoryCaseProblem(path, LineOf(keyNode.Start), "a system of links is not a name."));
                continue;
            }

            IEnumerable<YamlNode> ids = valueNode is YamlSequenceNode sequence ? sequence.Children : [valueNode];
            foreach (var idNode in ids)
            {
                if (idNode is YamlScalarNode { Value: { } value } idScalar && !IsNull(idScalar) && value.Trim().Length > 0)
                {
                    aliases.Add(new RepositoryCaseAlias(system.Trim(), value.Trim()));
                }
                else
                {
                    problems.Add(new RepositoryCaseProblem(path, LineOf(idNode.Start), $"the links of {system.Trim()} must be an id or a list of ids, e.g. {system.Trim()}: 491."));
                }
            }
        }
    }

    private static string? Single(YamlNode node, string key, string path, List<RepositoryCaseProblem> problems)
    {
        if (node is YamlScalarNode scalar)
        {
            return IsNull(scalar) ? null : scalar.Value?.Trim();
        }

        problems.Add(new RepositoryCaseProblem(path, LineOf(node.Start), $"{key} must be a single value, not a {KindOf(node)}."));
        return null;
    }

    private static object? ValueOf(YamlNode node)
    {
        return node switch
        {
            YamlScalarNode scalar => IsNull(scalar) ? null : scalar.Value,
            YamlSequenceNode sequence => (IReadOnlyList<object?>)[.. sequence.Children.Select(ValueOf)],
            YamlMappingNode mapping => mapping.Children
                .Where(child => child.Key is YamlScalarNode { Value: not null })
                .GroupBy(child => ((YamlScalarNode)child.Key).Value!, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => ValueOf(group.Last().Value), StringComparer.Ordinal) as IReadOnlyDictionary<string, object?>,
            _ => null,
        };
    }

    // A plain ~, null or nothing; a quoted "null" is the text.
    private static bool IsNull(YamlScalarNode scalar)
    {
        return (scalar.Style is ScalarStyle.Plain or ScalarStyle.Any) && (scalar.Value is null or "" or "~" or "null" or "Null" or "NULL");
    }

    private static string KindOf(YamlNode node)
    {
        return node switch
        {
            YamlSequenceNode => "list",
            YamlMappingNode => "mapping",
            _ => "single value",
        };
    }

    // The YAML's line 1 is the file's line 2, after the opening ---.
    private static int LineOf(Mark mark)
    {
        return (int)Math.Max(1, mark.Line) + 1;
    }

    // YamlDotNet starts its messages with the marks, "(Line: 2, Col: 1, Idx: 9) - (Line: 2, Col: 3, Idx: 11): ".
    private static string YamlMessage(YamlException exception)
    {
        var message = MarksPattern().Replace(exception.Message, string.Empty).Trim();
        if (exception.InnerException is { Message.Length: > 0 } inner && !message.Contains(inner.Message, StringComparison.Ordinal))
        {
            message = $"{message.TrimEnd('.')}: {inner.Message}";
        }

        return message.EndsWith('.') ? message : message + ".";
    }

    private static (string? Preconditions, IReadOnlyList<TestCaseStep> Steps) ReadBody(string[] lines, int start, string path, List<RepositoryCaseProblem> problems)
    {
        var section = Section.Note;
        int? preconditionsLine = null;
        int? stepsLine = null;
        var preconditions = new List<string>();
        var steps = new StepsReader(path, problems);
        Fence? fence = null;
        for (var index = start; index < lines.Length; index++)
        {
            var line = lines[index];
            var number = index + 1;

            // Inside a code fence a line is text, never a heading; a step's own fences are its reader's.
            if (section == Section.Steps && steps.InFence)
            {
                steps.Read(line, number);
                continue;
            }

            if (fence is { } open && section != Section.Steps)
            {
                if (open.ClosedBy(line))
                {
                    fence = null;
                }

                AddPrecondition(line);
                continue;
            }

            if (HeadingPattern().Match(line) is { Success: true } heading)
            {
                var level = heading.Groups["level"].Length;
                var title = heading.Groups["title"].Value;
                if (level <= 2)
                {
                    if (section == Section.Steps)
                    {
                        steps.Finish();
                    }

                    section = (level, title) switch
                    {
                        (2, PreconditionsHeading) => Section.Preconditions,
                        (2, StepsHeading) => Section.Steps,
                        _ => Section.Note,
                    };

                    // A section that is there twice is reported, and its second one is a note.
                    if ((section == Section.Preconditions && !Once(ref preconditionsLine, number, PreconditionsHeading))
                        || (section == Section.Steps && !Once(ref stepsLine, number, StepsHeading)))
                    {
                        section = Section.Note;
                    }

                    continue;
                }

                if (section == Section.Steps)
                {
                    steps.Read(line, number);
                    continue;
                }
            }

            if (section == Section.Steps)
            {
                steps.Read(line, number);
                continue;
            }

            fence = Fence.Opening(line);
            AddPrecondition(line);
        }

        if (section == Section.Steps)
        {
            steps.Finish();
        }

        steps.End();
        if (stepsLine is null)
        {
            problems.Add(new RepositoryCaseProblem(path, null, "## Steps is required: one ordered list of the case's steps, numbered from 1."));
        }
        else if (steps.Items == 0)
        {
            problems.Add(new RepositoryCaseProblem(path, stepsLine, "## Steps has no step: one ordered list of the case's steps, numbered from 1 (1. …, 2. …)."));
        }

        var text = string.Join('\n', preconditions.SkipWhile(string.IsNullOrWhiteSpace).Reverse().SkipWhile(string.IsNullOrWhiteSpace).Reverse());
        return (text.Length == 0 ? null : text, steps.Steps);

        void AddPrecondition(string line)
        {
            if (section == Section.Preconditions)
            {
                preconditions.Add(line.TrimEnd());
            }
        }

        bool Once(ref int? seen, int number, string name)
        {
            if (seen is { } first)
            {
                problems.Add(new RepositoryCaseProblem(path, number, $"## {name} is there twice (line {first} and here); a case has one."));
                return false;
            }

            seen = number;
            return true;
        }
    }

    // A closing run of # belongs to the heading only after a space ("## Steps ##"); "## Steps#" is the title "Steps#".
    [GeneratedRegex(@"^(?<level>#{1,6})(?:[ \t]+(?<title>.*?))?(?:[ \t]+#+)?[ \t]*\z", RegexOptions.CultureInvariant)]
    private static partial Regex HeadingPattern();

    [GeneratedRegex(@"^(?<number>[0-9]{1,9})\.(?:[ \t]+(?<text>.*))?\z", RegexOptions.CultureInvariant)]
    private static partial Regex ItemPattern();

    [GeneratedRegex(@"^ {0,3}(?<marker>`{3,}|~{3,})", RegexOptions.CultureInvariant)]
    private static partial Regex FencePattern();

    [GeneratedRegex(@"^\(Line: [0-9]+, Col: [0-9]+, Idx: [0-9]+\) - \(Line: [0-9]+, Col: [0-9]+, Idx: [0-9]+\):\s*", RegexOptions.CultureInvariant)]
    private static partial Regex MarksPattern();

    // A code fence: its character and length; a line of at least as many of them, and nothing else, closes it (indented
    // as much as a step's text, or not).
    private readonly record struct Fence(char Character, int Length)
    {
        public static Fence? Opening(string line)
        {
            return FencePattern().Match(line) is { Success: true } match
                ? new Fence(match.Groups["marker"].Value[0], match.Groups["marker"].Length)
                : null;
        }

        public bool ClosedBy(string line)
        {
            var trimmed = line.Trim();
            var marker = Character;
            return trimmed.Length >= Length
                && trimmed.All(character => character == marker);
        }
    }

    private sealed record FrontMatter(string Id, string Title, string? Priority, string? Test, IReadOnlyList<RepositoryCaseAlias> Aliases, IReadOnlyDictionary<string, object?> Properties);

    // The list of ## Steps, line by line.
    private sealed class StepsReader(string path, List<RepositoryCaseProblem> problems)
    {
        private readonly List<TestCaseStep> steps = [];
        private readonly List<string> action = [];
        private List<string>? expected;
        private int? current;
        private int expectedLine;
        private int lastNumber;
        private Paragraph paragraph;
        private Fence? fence;
        private int fenceLine;
        private bool reported;

        public IReadOnlyList<TestCaseStep> Steps => steps;

        // The items seen, those with a problem too.
        public int Items { get; private set; }

        public bool InFence => fence is not null;

        public void Read(string line, int number)
        {
            if (fence is { } open)
            {
                if (open.ClosedBy(line))
                {
                    fence = null;
                }

                return;
            }

            if (string.IsNullOrWhiteSpace(line))
            {
                paragraph = Paragraph.None;
                reported = false;
                return;
            }

            if (ItemPattern().Match(line) is { Success: true } item)
            {
                Start(int.Parse(item.Groups["number"].ValueSpan, provider: System.Globalization.CultureInfo.InvariantCulture), item.Groups["text"].Value.Trim(), number);
                return;
            }

            var trimmed = line.Trim();
            if (char.IsWhiteSpace(line[0]) && current is not null)
            {
                Indented(trimmed, number);
                return;
            }

            if (trimmed.StartsWith(ExpectedPrefix, StringComparison.Ordinal))
            {
                Problem(number, current is null
                    ? "an Expected: line without a step: it belongs indented under the step it expects (1. …, then the indented Expected: …)."
                    : $"an Expected: line that is not indented under step {current}: indent it like the step's text.");
                reported = true;
                return;
            }

            if (!reported)
            {
                Problem(number, "## Steps holds one ordered list, numbered from 1: this line is neither a step (1. …) nor indented under one.");
                reported = true;
            }
        }

        public void Finish()
        {
            if (current is not { } number)
            {
                return;
            }

            var actionText = string.Join(' ', action.Where(text => text.Length > 0));
            var expectedText = expected is null ? null : string.Join(' ', expected.Where(text => text.Length > 0));
            if (expected is not null && expectedText!.Length == 0)
            {
                Problem(expectedLine, $"the Expected: line of step {number} is empty; leave it out for a step without an expected result.");
            }

            if (actionText.Length > 0)
            {
                steps.Add(new TestCaseStep(number, actionText, string.IsNullOrEmpty(expectedText) ? null : expectedText));
            }

            current = null;
            expected = null;
            action.Clear();
            paragraph = Paragraph.None;
        }

        // The end of the file: a fence of a step that is not closed.
        public void End()
        {
            if (fence is not null)
            {
                Problem(fenceLine, "a code fence of a step is not closed.");
            }
        }

        private void Start(int number, string text, int line)
        {
            Finish();
            Items++;
            var next = lastNumber + 1;
            if (number != next)
            {
                Problem(line, lastNumber == 0
                    ? $"the steps are numbered from 1, and the first is {number}."
                    : $"step {number} follows step {lastNumber}: the steps are numbered from 1 without gaps, so this one is {next}.");
            }

            if (text.Length == 0)
            {
                Problem(line, $"step {number} has no action: the text after '{number}.' is what to do.");
            }

            lastNumber = number;
            current = number;
            action.Add(text);
            paragraph = Paragraph.Action;
            reported = false;
        }

        private void Indented(string trimmed, int number)
        {
            if (Fence.Opening(trimmed) is { } opening)
            {
                fence = opening;
                fenceLine = number;
                paragraph = Paragraph.Note;
                return;
            }

            if (trimmed.StartsWith(ExpectedPrefix, StringComparison.Ordinal))
            {
                if (expected is not null)
                {
                    Problem(number, $"step {current} has a second Expected: line (the first is line {expectedLine}); a step has one expected result.");
                }
                else
                {
                    expected = [trimmed[ExpectedPrefix.Length..].Trim()];
                    expectedLine = number;
                }

                paragraph = Paragraph.Expected;
                return;
            }

            switch (paragraph)
            {
                case Paragraph.Action:
                    action.Add(trimmed);
                    break;

                case Paragraph.Expected when expected is not null:
                    expected.Add(trimmed);
                    break;

                default:
                    paragraph = Paragraph.Note;
                    break;
            }
        }

        private void Problem(int line, string message)
        {
            problems.Add(new RepositoryCaseProblem(path, line, message));
        }
    }
}
