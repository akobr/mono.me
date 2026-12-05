using System.Text;
using System.Text.Json;
using _42.Testing.UI.Automation.Reporting.Testiny.Api;

namespace _42.Testing.UI.Automation.Reporting.Testiny;

// The steps of a Testiny case from its rich texts, which are Slate documents ({"t":"slate","v":1,"c":[…]}) in JSON
// strings. A STEPS case keeps them as a table in content_text: a row (tr) per step, its first cell (td) the action and
// its second the expected result, each cell paragraphs of text leaves. A TEXT case has one step: steps_text and
// expected_result_text. The text of the leaves is kept as written (inline code and bold lose their marks); paragraphs
// are joined by a new line. A text that is not a Slate document is taken as plain text.
internal static class TestinySteps
{
    public static IReadOnlyList<TestCaseStep> Parse(TestinyTestCase testCase)
    {
        ArgumentNullException.ThrowIfNull(testCase);

        if (Root(testCase.ContentText) is { } content && FindTable(content) is { } table)
        {
            var steps = new List<TestCaseStep>();
            foreach (var row in Children(table).Where(node => Type(node) == "tr"))
            {
                var cells = Children(row).Where(node => Type(node) == "td").Select(Text).ToList();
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

        var stepsText = PlainText(testCase.StepsText);
        var expectedText = PlainText(testCase.ExpectedResultText);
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

        return Root(value) is { } root ? Text(root) : value.Trim();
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

    // The text of a node: its leaves, with a new line between blocks (paragraphs, list items).
    private static string Text(JsonElement node)
    {
        var blocks = new List<string>();
        var current = new StringBuilder();
        Collect(node, blocks, current);
        if (current.Length > 0)
        {
            blocks.Add(current.ToString());
        }

        return string.Join('\n', blocks.Select(block => block.Trim()).Where(block => block.Length > 0));
    }

    private static void Collect(JsonElement node, List<string> blocks, StringBuilder current)
    {
        if (node.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        if (node.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.String)
        {
            current.Append(text.GetString());
            return;
        }

        var children = Children(node).ToList();
        var isBlock = Type(node) is "p" or "li" or "h1" or "h2" or "h3" or "blockquote" or "code_block";
        foreach (var child in children)
        {
            Collect(child, blocks, current);
        }

        if (isBlock && current.Length > 0)
        {
            blocks.Add(current.ToString());
            current.Clear();
        }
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
}
