using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using _42.Testing.UI.Automation.Reporting.Testiny.Api;
using _42.Testing.UI.Automation.Reporting.Testiny.UnitTests.Fakes;

namespace _42.Testing.UI.Automation.Reporting.Testiny.UnitTests;

// A case as markdown, with its precondition: the shapes of the CLI cases of 2SC (a precondition of bold, code and plain
// leaves in paragraphs; steps whose cells have code and two paragraphs), lists, links, marks side by side, escaping, and
// the plain reading of the same case, which keeps its text without marks.
public sealed class TestinyCaseMarkdownTests
{
    // The precondition of 2SC's case 491 (SCH-TYP-06): the reference line, the text, the Covers and the Automated lines.
    private static readonly string Precondition = Slate(
        Paragraph(Leaf("Reference", bold: true), Leaf(" "), Leaf("SCH-TYP-06", code: true), Leaf(" · "), Leaf("Role", bold: true), Leaf(" Owner · "), Leaf("Mode", bold: true), Leaf(" P")),
        Paragraph(Leaf("A type schema of "), Leaf("unt", code: true), Leaf(" that requires "), Leaf("req", code: true), Leaf(" (v1).")),
        Paragraph(Leaf("Covers", bold: true), Leaf(" "), Leaf("restore", code: true), Leaf(", "), Leaf("-f", code: true)),
        Paragraph(Leaf("Automated: "), Leaf("SchemaTypeTests.SchemaType_Restore", code: true)));

    private static readonly string StepsTable = Slate(new JsonObject
    {
        ["t"] = "t",
        ["children"] = new JsonArray(
            Row(Cell(Paragraph(Leaf("schema type restore unt --version 1", code: true))), Cell(Paragraph(Leaf("Refused with exit 2; no new version.")))),
            Row(
                Cell(Paragraph(Leaf("schema type set unt -i s.json --projectKey <B>", code: true)), Paragraph(Leaf("schema type set sbt -i s.json", code: true))),
                Cell(Paragraph(Leaf("\"Restored v1 of the schema for '"), Leaf("<rst>", code: true), Leaf("' as v3.\""))))),
    });

    private readonly FakeTestiny testiny = new();

    [Fact]
    public void Markdown_KeepsTheMarks_AndSeparatesTheBlocksByABlankLine()
    {
        TestinySteps.Markdown(Precondition).ShouldBe(string.Join("\n\n", new[]
        {
            "**Reference** `SCH-TYP-06` · **Role** Owner · **Mode** P",
            "A type schema of `unt` that requires `req` (v1).",
            "**Covers** `restore`, `-f`",
            "Automated: `SchemaTypeTests.SchemaType_Restore`",
        }));
        TestinySteps.Markdown(Precondition, "\n").Split('\n').Length.ShouldBe(4);
        TestinySteps.Markdown(null).ShouldBeEmpty();
        TestinySteps.Markdown("plain *text*").ShouldBe("plain *text*");
    }

    // Leaves with the same marks are one span, whitespace stays outside the marks, a code span is longer than the
    // backticks in it, and the markdown characters of plain text are escaped ('_' only at the edge of a word).
    [Fact]
    public void Markdown_MergesLeaves_EscapesText_AndFencesBackticks()
    {
        var text = Slate(Paragraph(
            Leaf("Bold ", bold: true),
            Leaf("words", bold: true, italic: true),
            Leaf(" then "),
            Leaf("a `tick`", code: true),
            Leaf(" and 2 * 3 < 4 [x] SFORM_HOME _x_ \\ "),
            Leaf("under ", underline: true)));

        TestinySteps.Markdown(text).ShouldBe("""**Bold** ***words*** then `` a `tick` `` and 2 \* 3 \< 4 \[x\] SFORM_HOME \_x\_ \\ **under**""");
    }

    [Fact]
    public void Markdown_WritesListsAndLinks()
    {
        var text = Slate(
            new JsonObject { ["t"] = "ul", ["children"] = new JsonArray(Item(Leaf("one")), Item(Leaf("two", code: true))) },
            new JsonObject { ["t"] = "ol", ["children"] = new JsonArray(Item(Leaf("first")), Item(Leaf("second"))) },
            Paragraph(Leaf("See "), new JsonObject { ["t"] = "a", ["url"] = "https://example.test/doc", ["children"] = new JsonArray(Leaf("the doc", bold: true)) }, Leaf(".")));

        TestinySteps.Markdown(text).ShouldBe("- one\n\n- `two`\n\n1. first\n\n2. second\n\nSee [**the doc**](https://example.test/doc).");
        TestinySteps.PlainText(text).ShouldBe("one\ntwo\nfirst\nsecond\nSee the doc.");
    }

    // The items of a nested list, and the other blocks of an item, are indented under the item's text; the item after them
    // is one of the outer list again.
    [Fact]
    public void Markdown_IndentsWhatAnItemHolds_UnderItsText()
    {
        var nested = new JsonObject { ["t"] = "ul", ["children"] = new JsonArray(Item(Leaf("child")), Item(Paragraph(Leaf("other")), CodeBlock("cmd1", "cmd2"))) };
        var text = Slate(
            new JsonObject { ["t"] = "ol", ["children"] = new JsonArray(Item(Paragraph(Leaf("parent")), nested, Paragraph(Leaf("more"))), Item(Leaf("second"))) },
            Paragraph(Leaf("After.")));

        TestinySteps.Markdown(text, "\n").ShouldBe("1. parent\n   - child\n   - other\n     ```\n     cmd1\n     cmd2\n     ```\n   more\n2. second\nAfter.");
        TestinySteps.PlainText(text).ShouldBe("parent\nchild\nother\ncmd1\ncmd2\nmore\nsecond\nAfter.");
    }

    [Theory]
    [InlineData("https://example.test/a?b=1#c_d", "https://example.test/a?b=1#c_d")]
    [InlineData("https://example.test/a)b", "<https://example.test/a)b>")]
    [InlineData("https://example.test/a_(b)", "<https://example.test/a_(b)>")]
    [InlineData("https://example.test/a b>c", "<https://example.test/a b\\>c>")]
    public void Markdown_WritesALinkWhoseUrlWouldEndIt_InAngleBrackets(string url, string destination)
    {
        var text = Slate(Paragraph(new JsonObject { ["t"] = "a", ["url"] = url, ["children"] = new JsonArray(Leaf("open")) }));

        TestinySteps.Markdown(text).ShouldBe($"[open]({destination})");
    }

    // The empty bullet an editor leaves at the end of a list has no block, and its prefix is not the next block's.
    [Fact]
    public void Markdown_AnEmptyLastItem_LeavesTheNextParagraphOutOfTheList()
    {
        var text = Slate(
            new JsonObject { ["t"] = "ul", ["children"] = new JsonArray(Item(Leaf("one")), Item(Leaf(string.Empty))) },
            new JsonObject { ["t"] = "ol", ["children"] = new JsonArray(Item(Leaf("first")), Item(Leaf(" "))) },
            Paragraph(Leaf("After the lists.")));

        TestinySteps.Markdown(text).ShouldBe("- one\n\n1. first\n\nAfter the lists.");
    }

    // A code block's lines are lines of a fenced block, as written (no escapes, no marks), the fence longer than any run
    // of backticks in them; read plainly, they are lines too.
    [Fact]
    public void Markdown_WritesACodeBlock_AsAFencedBlockOfItsLines()
    {
        var text = Slate(
            Paragraph(Leaf("Run:")),
            CodeBlock("sform story get a.b *", "echo ```done``` <x>"),
            Paragraph(Leaf("Then check.")));

        TestinySteps.Markdown(text).ShouldBe("Run:\n\n````\nsform story get a.b *\necho ```done``` <x>\n````\n\nThen check.");
        TestinySteps.PlainText(text).ShouldBe("Run:\nsform story get a.b *\necho ```done``` <x>\nThen check.");
        TestinySteps.Markdown(Slate(CodeBlock("cmd1", "cmd2"))).ShouldBe("```\ncmd1\ncmd2\n```");
    }

    [Fact]
    public void Parse_AsMarkdown_KeepsTheCodeOfTheCells_AndTheirParagraphs()
    {
        var testCase = new TestinyTestCase { Id = 491, Template = "STEPS", ContentText = StepsTable };

        TestinySteps.Parse(testCase, markdown: true).ShouldBe(
        [
            new TestCaseStep(1, "`schema type restore unt --version 1`", "Refused with exit 2; no new version."),
            new TestCaseStep(2, "`schema type set unt -i s.json --projectKey <B>`\n`schema type set sbt -i s.json`", "\"Restored v1 of the schema for '`<rst>`' as v3.\""),
        ]);
        TestinySteps.Parse(testCase)[1].Action.ShouldBe("schema type set unt -i s.json --projectKey <B>\nschema type set sbt -i s.json");
    }

    [Fact]
    public async Task GetCaseMarkdownAsync_ReadsThePrecondition_AndTheStepsAsMarkdown()
    {
        testiny.Intercept = (request, _) => Task.FromResult<HttpResponseMessage?>(request.Path switch
        {
            "testcase/find" => Json(new JsonObject
            {
                ["data"] = new JsonArray(new JsonObject
                {
                    ["id"] = 491,
                    ["title"] = "`schema type restore --version` stores an earlier version",
                    ["template"] = "STEPS",
                    ["precondition_text"] = Precondition,
                    ["content_text"] = StepsTable,
                }),
            }),
            _ => null,
        });
        var source = Source();

        var markdown = await source.GetCaseMarkdownAsync("TC-491", TestContext.Current.CancellationToken);
        var details = await source.GetCaseAsync("491", TestContext.Current.CancellationToken);
        var none = await source.GetCaseMarkdownAsync("SCH-TYP-06", TestContext.Current.CancellationToken);

        markdown.ShouldNotBeNull();
        markdown.Id.ShouldBe("TC-491");
        markdown.Title.ShouldBe("`schema type restore --version` stores an earlier version");
        markdown.Precondition!.ShouldStartWith("**Reference** `SCH-TYP-06`");
        markdown.Steps[0].Action.ShouldBe("`schema type restore unt --version 1`");
        details!.Steps[0].Action.ShouldBe("schema type restore unt --version 1");
        none.ShouldBeNull();
        testiny.Requests.Count(request => request.Path == "testcase/find").ShouldBe(2);
        testiny.Requests.First(request => request.Path == "testcase/find").Json.GetProperty("omitLargeValues").GetBoolean().ShouldBeFalse();
    }

    [Fact]
    public async Task GetCaseMarkdownAsync_GivesNoPrecondition_WhenTheCaseHasNone()
    {
        testiny.Intercept = (request, _) => Task.FromResult<HttpResponseMessage?>(request.Path switch
        {
            "testcase/find" => Json(new JsonObject { ["data"] = new JsonArray(new JsonObject { ["id"] = 2, ["title"] = "Bulk create", ["template"] = "STEPS", ["content_text"] = StepsTable }) }),
            _ => null,
        });

        var markdown = await Source().GetCaseMarkdownAsync("2", TestContext.Current.CancellationToken);
        var missing = await Source().GetCaseMarkdownAsync("3", TestContext.Current.CancellationToken);

        markdown!.Precondition.ShouldBeNull();
        markdown.Steps.Count.ShouldBe(2);
        missing.ShouldBeNull();
    }

    private static string Slate(params JsonNode[] content)
    {
        return new JsonObject { ["t"] = "slate", ["v"] = 1, ["c"] = new JsonArray(content) }.ToJsonString();
    }

    private static JsonObject Row(params JsonNode[] cells)
    {
        return new JsonObject { ["t"] = "tr", ["children"] = new JsonArray(cells) };
    }

    private static JsonObject Cell(params JsonNode[] paragraphs)
    {
        return new JsonObject { ["t"] = "td", ["children"] = new JsonArray(paragraphs) };
    }

    private static JsonObject Paragraph(params JsonNode[] leaves)
    {
        return new JsonObject { ["t"] = "p", ["children"] = new JsonArray(leaves) };
    }

    private static JsonObject Item(params JsonNode[] leaves)
    {
        return new JsonObject { ["t"] = "li", ["children"] = new JsonArray(leaves) };
    }

    // A code block of the editor (Plate): a code_line per line, each with its leaves.
    private static JsonObject CodeBlock(params string[] lines)
    {
        return new JsonObject { ["t"] = "code_block", ["children"] = new JsonArray([.. lines.Select(line => (JsonNode)new JsonObject { ["t"] = "code_line", ["children"] = new JsonArray(Leaf(line)) })]) };
    }

    private static JsonObject Leaf(string text, bool code = false, bool bold = false, bool italic = false, bool underline = false)
    {
        var leaf = new JsonObject { ["text"] = text };
        foreach (var (name, set) in new[] { ("code", code), ("bold", bold), ("italic", italic), ("underline", underline) })
        {
            if (set)
            {
                leaf[name] = true;
            }
        }

        return leaf;
    }

    private static HttpResponseMessage Json(JsonNode node)
    {
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(node.ToJsonString(), Encoding.UTF8, "application/json") };
    }

    private TestinyStepSource Source()
    {
        var options = new TestinyOptions { BaseUrl = FakeTestiny.BaseUrl, ApiKey = "secret-key", ProjectId = 42, CaseUrlTemplate = string.Empty };
        return new TestinyStepSource(new TestinyClient(new HttpClient(testiny), options), options);
    }
}
