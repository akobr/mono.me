using System.Text;
using System.Text.Json;
using _42.Testing.UI.Automation.Reporting.Testiny.Api;

namespace _42.Testing.UI.Automation.Reporting.Testiny;

// The steps of a Testiny case from its rich texts, which are Slate documents ({"t":"slate","v":1,"c":[…]}) in JSON
// strings. A STEPS case keeps them as a table in content_text: a row (tr) per step, its first cell (td) the action and
// its second the expected result, each cell paragraphs of text leaves. A TEXT case has one step: steps_text and
// expected_result_text. The text of the leaves is kept as written (inline code and bold lose their marks); paragraphs
// are joined by a new line, and so are the lines of a code block (code_block of code_line nodes). A text that is not a
// Slate document is taken as plain text. As markdown (e.g. for a case file of repository mode), a leaf keeps its marks
// (`code`, **bold**, *italic*, ~~struck~~; an underline as bold), a link is [text](url), a list item starts with "- " or
// "N. " and its other blocks, a nested list too, are indented under its text, a code block is a fenced block of its lines
// as written, and the markdown characters of plain text are escaped.
internal static class TestinySteps
{
    // The characters of plain text that markdown would read: '_' only at the edge of a word (CommonMark takes an
    // underscore inside a word as text).
    private const string MarkdownSpecial = "\\`*<[]";

    public static IReadOnlyList<TestCaseStep> Parse(TestinyTestCase testCase, bool markdown = false)
    {
        ArgumentNullException.ThrowIfNull(testCase);

        if (Root(testCase.ContentText) is { } content && FindTable(content) is { } table)
        {
            var steps = new List<TestCaseStep>();
            foreach (var row in Children(table).Where(node => Type(node) == "tr"))
            {
                var cells = Children(row).Where(node => Type(node) == "td").Select(cell => Text(cell, markdown, "\n")).ToList();
                var action = cells.Count > 0 ? cells[0] : string.Empty;
                var expected = cells.Count > 1 ? cells[1] : string.Empty;
                if (action.Length == 0 && expected.Length == 0)
                {
                    continue;
                }

                steps.Add(new TestCaseStep(steps.Count + 1, action, expected.Length == 0 ? null : expected));
            }

            return steps;
        }

        var stepsText = markdown ? Markdown(testCase.StepsText, "\n") : PlainText(testCase.StepsText);
        var expectedText = markdown ? Markdown(testCase.ExpectedResultText, "\n") : PlainText(testCase.ExpectedResultText);
        return stepsText.Length == 0 && expectedText.Length == 0
            ? []
            : [new TestCaseStep(1, stepsText, expectedText.Length == 0 ? null : expectedText)];
    }

    // The text of a rich text field: the paragraphs of a Slate document, or the value itself.
    internal static string PlainText(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        return Root(value) is { } root ? Text(root, markdown: false, "\n") : value.Trim();
    }

    // A rich text field as markdown, its blocks separated by a blank line (separator); a value that is not a Slate
    // document as it is.
    internal static string Markdown(string? value, string separator = "\n\n")
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        return Root(value) is { } root ? Text(root, markdown: true, separator) : value.Trim();
    }

    private static JsonElement? Root(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || !value.TrimStart().StartsWith('{'))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(value);
            var root = document.RootElement;
            return root.ValueKind == JsonValueKind.Object && root.TryGetProperty("t", out var type) && type.ValueKind == JsonValueKind.String && type.GetString() == "slate"
                ? root.Clone()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // The first table of the document, depth first.
    private static JsonElement? FindTable(JsonElement node)
    {
        if (Type(node) == "t")
        {
            return node;
        }

        foreach (var child in Children(node))
        {
            if (FindTable(child) is { } table)
            {
                return table;
            }
        }

        return null;
    }

    // The text of a node: its leaves, with the separator between blocks (paragraphs, list items).
    private static string Text(JsonElement node, bool markdown, string separator)
    {
        var collector = new Collector(markdown);
        collector.Collect(node);
        collector.EndBlock();
        return string.Join(separator, collector.Blocks);
    }

    // The children of a node: "children" in the document's nodes, "c" at its root.
    private static IEnumerable<JsonElement> Children(JsonElement node)
    {
        if (node.ValueKind != JsonValueKind.Object)
        {
            yield break;
        }

        foreach (var name in new[] { "children", "c" })
        {
            if (node.TryGetProperty(name, out var children) && children.ValueKind == JsonValueKind.Array)
            {
                foreach (var child in children.EnumerateArray())
                {
                    yield return child;
                }

                yield break;
            }
        }
    }

    private static string? Type(JsonElement node)
    {
        return node.ValueKind == JsonValueKind.Object && node.TryGetProperty("t", out var type) && type.ValueKind == JsonValueKind.String ? type.GetString() : null;
    }

    private static bool Mark(JsonElement leaf, string name)
    {
        return leaf.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;
    }

    // The plain text of a leaf with its markdown characters escaped.
    private static string Escape(string text)
    {
        var builder = new StringBuilder(text.Length + 8);
        for (var index = 0; index < text.Length; index++)
        {
            var character = text[index];
            var edge = character == '_'
                && (index == 0 || !char.IsLetterOrDigit(text[index - 1]) || index == text.Length - 1 || !char.IsLetterOrDigit(text[index + 1]));
            if (edge || MarkdownSpecial.Contains(character, StringComparison.Ordinal))
            {
                builder.Append('\\');
            }

            builder.Append(character);
        }

        return builder.ToString();
    }

    // A code span longer than any run of backticks in the text, padded when the text starts or ends with one.
    private static string Code(string text)
    {
        var longest = 0;
        var run = 0;
        foreach (var character in text)
        {
            run = character == '`' ? run + 1 : 0;
            longest = Math.Max(longest, run);
        }

        var fence = new string('`', longest + 1);
        var padding = text.StartsWith('`') || text.EndsWith('`') ? " " : string.Empty;
        return $"{fence}{padding}{text}{padding}{fence}";
    }

    // The destination of a link: in angle brackets when a character of the URL (a parenthesis, a space) would end it.
    private static string Destination(string url)
    {
        var written = url.ReplaceLineEndings(string.Empty);
        return written.Any(character => character is '(' or ')' or '<' or '>' || char.IsWhiteSpace(character))
            ? $"<{written.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("<", "\\<", StringComparison.Ordinal).Replace(">", "\\>", StringComparison.Ordinal)}>"
            : written;
    }

    // The blocks of a node's text. As markdown, the leaves of a run that share their marks are written as one, so that
    // two bold leaves side by side are one bold span.
    private sealed class Collector(bool markdown)
    {
        private readonly StringBuilder current = new();
        private readonly StringBuilder pending = new();
        private (bool Code, bool Bold, bool Italic, bool Struck) pendingMarks;

        // The marker of a list item, for its first block; its other blocks are indented under its text.
        private string? prefix;
        private string indent = string.Empty;

        public List<string> Blocks { get; } = [];

        public void Collect(JsonElement node)
        {
            if (node.ValueKind != JsonValueKind.Object)
            {
                return;
            }

            if (node.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.String)
            {
                Leaf(node, text.GetString() ?? string.Empty);
                return;
            }

            var type = Type(node);
            if (markdown && type is "a" or "link" && Url(node) is { } url)
            {
                Flush();
                var inner = new Collector(markdown);
                foreach (var child in Children(node))
                {
                    inner.Collect(child);
                }

                inner.Flush();
                current.Append('[').Append(inner.current.ToString().Trim()).Append("](").Append(Destination(url)).Append(')');
                return;
            }

            if (markdown && type is "ul" or "ol")
            {
                var number = 0;
                var outer = indent;
                foreach (var item in Children(node))
                {
                    number++;
                    EndBlock();
                    var marker = type == "ol" ? $"{number}. " : "- ";
                    prefix = outer + marker;
                    indent = outer + new string(' ', marker.Length);
                    Collect(item);
                    EndBlock();

                    // An item without text leaves its prefix unused: it is not the next block's.
                    prefix = null;
                }

                indent = outer;
                return;
            }

            if (type == "code_block")
            {
                CodeBlock(node);
                return;
            }

            var isBlock = type is "p" or "li" or "lic" or "h1" or "h2" or "h3" or "blockquote";
            foreach (var child in Children(node))
            {
                Collect(child);
            }

            if (isBlock)
            {
                EndBlock();
            }
        }

        // The end of a block: its text, trimmed, is a block unless it is empty.
        public void EndBlock()
        {
            Flush();
            var block = current.ToString().Trim();
            current.Clear();
            if (block.Length > 0)
            {
                Add(block);
            }
        }

        // The text of a node's leaves as written, without marks or escapes.
        private static string Raw(JsonElement node)
        {
            if (node.ValueKind != JsonValueKind.Object)
            {
                return string.Empty;
            }

            if (node.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.String)
            {
                return text.GetString() ?? string.Empty;
            }

            return string.Concat(Children(node).Select(Raw));
        }

        // A fence of backticks longer than any run of them in the code, and at least three.
        private static string FenceOf(string code)
        {
            var longest = 0;
            var run = 0;
            foreach (var character in code)
            {
                run = character == '`' ? run + 1 : 0;
                longest = Math.Max(longest, run);
            }

            return new string('`', Math.Max(3, longest + 1));
        }

        private static string? Url(JsonElement node)
        {
            foreach (var name in new[] { "url", "href" })
            {
                if (node.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 } url)
                {
                    return url;
                }
            }

            return null;
        }

        // A block with the marker of its list item, or indented under its text, and so are its other lines.
        private void Add(string block)
        {
            Blocks.Add((prefix ?? indent) + block.Replace("\n", "\n" + indent, StringComparison.Ordinal));
            prefix = null;
        }

        // A code block: its lines (code_line nodes, or its leaves as one line) joined by a new line, as written. As
        // markdown a fenced block.
        private void CodeBlock(JsonElement node)
        {
            EndBlock();
            var children = Children(node).ToList();
            var lines = children.Any(child => Type(child) == "code_line")
                ? children.Select(child => Raw(child).TrimEnd('\r', '\n'))
                : [Raw(node)];
            var code = string.Join("\n", lines).Trim('\n');
            if (code.Trim().Length == 0)
            {
                return;
            }

            var block = code;
            if (markdown)
            {
                var fence = FenceOf(code);
                block = $"{fence}\n{code}\n{fence}";
            }

            Add(block);
        }

        private void Leaf(JsonElement leaf, string text)
        {
            if (!markdown)
            {
                current.Append(text);
                return;
            }

            var marks = (Mark(leaf, "code"), Mark(leaf, "bold") || Mark(leaf, "underline"), Mark(leaf, "italic"), Mark(leaf, "strikethrough"));
            if (pending.Length > 0 && marks != pendingMarks)
            {
                Flush();
            }

            pendingMarks = marks;
            pending.Append(text);
        }

        // The pending run of leaves as markdown; whitespace at its edges stays outside its marks.
        private void Flush()
        {
            if (pending.Length == 0)
            {
                return;
            }

            var text = pending.ToString();
            pending.Clear();
            var core = text.Trim();
            if (core.Length == 0)
            {
                current.Append(text);
                return;
            }

            var start = text.IndexOf(core, StringComparison.Ordinal);
            var (code, bold, italic, struck) = pendingMarks;
            var written = code ? Code(core) : Escape(core);
            written = italic ? $"*{written}*" : written;
            written = bold ? $"**{written}**" : written;
            written = struck ? $"~~{written}~~" : written;
            current.Append(text[..start]).Append(written).Append(text[(start + core.Length)..]);
        }
    }
}
