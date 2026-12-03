using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using _42.Testing.UI.Automation.Reporting.Testiny.Api;
using _42.Testing.UI.Automation.Reporting.Testiny.UnitTests.Fakes;
using Microsoft.Extensions.Configuration;

namespace _42.Testing.UI.Automation.Reporting.Testiny.UnitTests;

public sealed class TestinyStepsTests
{
    // The shape of content_text of a STEPS case (TC-2 of 2SP): a table, a row per step, cells of paragraphs of leaves.
    private static readonly string StepsTable = Slate(new JsonObject
    {
        ["t"] = "t",
        ["columns"] = 2,
        ["children"] = new JsonArray(
            Row(Cell(Paragraph(Leaf("Open the Annotations page and wait until \"Reload the catalog\" is enabled"))), Cell(Paragraph(Leaf("The grid \"Annotations\" and the box \"Filter annotations\" are shown")))),
            Row(Cell(Paragraph(Leaf("Type rst."), Leaf("<r>", code: true), Leaf(" into \"Keys\""))), Cell(Paragraph(Leaf("Summary \"1 new\"")), Paragraph(Leaf("The Review row shows \"New\"")))),
            Row(Cell(Paragraph(Leaf(string.Empty))), Cell(Paragraph(Leaf(string.Empty)))),
            Row(Cell(Paragraph(Leaf("Click \"Done\""))))),
    });

    private readonly FakeTestiny testiny = new();

    [Fact]
    public void Parse_ReadsTheRowsOfAStepsTable_AsNumberedSteps()
    {
        var steps = TestinySteps.Parse(new TestinyTestCase { Id = 2, Template = "STEPS", ContentText = StepsTable });

        steps.ShouldBe(
        [
            new TestCaseStep(1, "Open the Annotations page and wait until \"Reload the catalog\" is enabled", "The grid \"Annotations\" and the box \"Filter annotations\" are shown"),
            new TestCaseStep(2, "Type rst.<r> into \"Keys\"", "Summary \"1 new\"\nThe Review row shows \"New\""),
            new TestCaseStep(3, "Click \"Done\"", null),
        ]);
    }

    [Fact]
    public void Parse_ReadsATextCase_AsOneStep_AndPlainText_AsIs()
    {
        var text = TestinySteps.Parse(new TestinyTestCase { Id = 3, Template = "TEXT", StepsText = Slate(Paragraph(Leaf("Sign in"))), ExpectedResultText = "The organizations are listed" });
        var empty = TestinySteps.Parse(new TestinyTestCase { Id = 4, Template = "TEXT" });

        text.ShouldBe([new TestCaseStep(1, "Sign in", "The organizations are listed")]);
        empty.ShouldBeEmpty();
        TestinySteps.PlainText("{ not json").ShouldBe("{ not json");
        TestinySteps.PlainText("{\"t\":123}").ShouldBe("{\"t\":123}");
    }

    [Fact]
    public async Task GetStepsAsync_FindsTheCaseWithItsValues_InTheProject()
    {
        testiny.Intercept = (request, _) => Task.FromResult<HttpResponseMessage?>(request.Path switch
        {
            "testcase/find" => Json(new JsonObject { ["data"] = new JsonArray(new JsonObject { ["id"] = 2, ["template"] = "STEPS", ["content_text"] = StepsTable }) }),
            _ => null,
        });
        var source = Source(new TestinyOptions { BaseUrl = FakeTestiny.BaseUrl, ApiKey = "secret-key", ProjectId = 42, CaseUrlTemplate = string.Empty });

        var steps = await source.GetStepsAsync("2", TestContext.Current.CancellationToken);
        var none = await source.GetStepsAsync("TC-x", TestContext.Current.CancellationToken);

        steps.Count.ShouldBe(3);
        none.ShouldBeEmpty();
        source.System.ShouldBe("Testiny");
        var request = testiny.Requests.ShouldHaveSingleItem();
        request.Path.ShouldBe("testcase/find");
        request.Json.GetProperty("ids")[0].GetInt64().ShouldBe(2);
        request.Json.GetProperty("filter").GetProperty("project_id").GetInt64().ShouldBe(42);
        request.Json.GetProperty("omitLargeValues").GetBoolean().ShouldBeFalse();
    }

    [Fact]
    public async Task GetCaseAsync_GivesTheTitle_AndTheLinkWithTheProjectKeyAndTheCasesFolder()
    {
        testiny.Intercept = (request, _) => Task.FromResult<HttpResponseMessage?>(request.Path switch
        {
            "testcase/find" => Json(new JsonObject
            {
                ["data"] = new JsonArray(new JsonObject
                {
                    ["id"] = 181,
                    ["title"] = "Title and Markdown description save",
                    ["template"] = "STEPS",
                    ["content_text"] = StepsTable,
                    ["testcase_folder_testcase_values"] = new JsonObject { ["testcase_id"] = 181, ["testcase_folder_id"] = 62 },
                }),
            }),
            "project/42" => Json(new JsonObject { ["id"] = 42, ["project_key"] = "2SP" }),
            _ => null,
        });
        var source = Source(new TestinyOptions { BaseUrl = "https://app.testiny.io/api/v1/", ApiKey = "secret-key", ProjectId = 42 }, FakeTestiny.BaseUrl);

        var first = await source.GetCaseAsync("TC-181", TestContext.Current.CancellationToken);
        var second = await source.GetCaseAsync("181", TestContext.Current.CancellationToken);

        first.ShouldNotBeNull();
        first.Title.ShouldBe("Title and Markdown description save");
        first.Url.ShouldBe(new Uri("https://app.testiny.io/2SP/testcases/tcf/62/tc/181"));
        first.Steps.Count.ShouldBe(3);
        second!.Url.ShouldBe(first.Url);
        testiny.Requests.Count(request => request.Path == "project/42").ShouldBe(1);
        var map = testiny.Requests.First(request => request.Path == "testcase/find").Json.GetProperty("map")[0];
        map.GetProperty("entities").EnumerateArray().Select(item => item.GetString()).ShouldBe(["testcase", "testcase_folder"]);
    }

    [Fact]
    public async Task GetCaseAsync_LeavesOutTheLink_WithoutTheProjectKeyOrTheFolder()
    {
        testiny.Intercept = (request, _) => Task.FromResult<HttpResponseMessage?>(request.Path switch
        {
            "testcase/find" => Json(new JsonObject { ["data"] = new JsonArray(new JsonObject { ["id"] = 2, ["title"] = "Bulk create", ["template"] = "STEPS", ["content_text"] = StepsTable }) }),
            "project/42" => new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("{}", Encoding.UTF8, "application/json") },
            _ => null,
        });
        var source = Source(new TestinyOptions { BaseUrl = FakeTestiny.BaseUrl, ApiKey = "secret-key", ProjectId = 42 });

        var details = await source.GetCaseAsync("2", TestContext.Current.CancellationToken);

        details.ShouldNotBeNull();
        details.Title.ShouldBe("Bulk create");
        details.Url.ShouldBeNull();
        details.Steps.Count.ShouldBe(3);
    }

    [Theory]
    [InlineData("{AppUrl}/{ProjectKey}/testcases/tcf/{FolderId}/tc/{CaseId}", "2SP", 62L, "https://app.testiny.io/2SP/testcases/tcf/62/tc/181")]
    [InlineData("{AppUrl}/{ProjectId}/testcases/{CaseId}", null, null, "https://app.testiny.io/42/testcases/181")]
    [InlineData("{AppUrl}/{ProjectKey}/testcases/tc/{CaseId}", null, 62L, null)]
    [InlineData("{AppUrl}/{ProjectKey}/testcases/tcf/{FolderId}/tc/{CaseId}", "2SP", null, null)]
    [InlineData("", "2SP", 62L, null)]
    public void FormatCaseUrl_FillsTheTemplate_OrGivesNoLink(string template, string? key, long? folder, string? expected)
    {
        var options = new TestinyOptions { ProjectId = 42, CaseUrlTemplate = template };

        options.FormatCaseUrl(181, key, folder)?.AbsoluteUri.ShouldBe(expected);
        (options.FormatCaseUrl(181, key, folder) is null).ShouldBe(expected is null);
    }

    [Fact]
    public void CreateStepSource_ValidatesTheSection_AsTheReporterDoes()
    {
        var section = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Reporting:Testiny:ProjectId"] = "1" }).Build().GetSection("Reporting:Testiny");
        var configured = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Reporting:Testiny:ProjectId"] = "1", ["Reporting:Testiny:ApiKey"] = "secret-key" }).Build().GetSection("Reporting:Testiny");

        var exception = Should.Throw<InvalidOperationException>(() => TestinyReporterProvider.Instance.CreateStepSource(new ServiceCollectionProvider(), section));
        var source = TestinyReporterProvider.Instance.CreateStepSource(new ServiceCollectionProvider(), configured);

        exception.Message.ShouldContain("ApiKey is empty");
        source.ShouldBeOfType<TestinyStepSource>().System.ShouldBe("Testiny");
    }

    private static string Slate(JsonNode content)
    {
        return new JsonObject { ["t"] = "slate", ["v"] = 1, ["c"] = new JsonArray(content) }.ToJsonString();
    }

    private static JsonObject Row(params JsonNode[] cells)
    {
        return new JsonObject { ["t"] = "tr", ["rid"] = "row", ["children"] = new JsonArray(cells) };
    }

    private static JsonObject Cell(params JsonNode[] paragraphs)
    {
        return new JsonObject { ["t"] = "td", ["children"] = new JsonArray(paragraphs) };
    }

    private static JsonObject Paragraph(params JsonNode[] leaves)
    {
        return new JsonObject { ["t"] = "p", ["children"] = new JsonArray(leaves) };
    }

    private static JsonObject Leaf(string text, bool code = false)
    {
        var leaf = new JsonObject { ["text"] = text };
        if (code)
        {
            leaf["code"] = true;
        }

        return leaf;
    }

    private sealed class ServiceCollectionProvider : IServiceProvider
    {
        public object? GetService(Type serviceType)
        {
            return null;
        }
    }

    private TestinyStepSource Source(TestinyOptions options, string? clientBaseUrl = null)
    {
        var clientOptions = new TestinyOptions { BaseUrl = clientBaseUrl ?? options.BaseUrl, ApiKey = options.ApiKey, ProjectId = options.ProjectId };
        return new TestinyStepSource(new TestinyClient(new HttpClient(testiny), clientOptions), options);
    }

    private static HttpResponseMessage Json(JsonNode node)
    {
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(node.ToJsonString(), Encoding.UTF8, "application/json") };
    }
}
