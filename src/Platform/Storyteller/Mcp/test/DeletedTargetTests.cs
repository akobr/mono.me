using System.Net;

using _42.Platform.Storyteller.Mcp.UnitTests.Support;

using Newtonsoft.Json.Linq;

namespace _42.Platform.Storyteller.Mcp.UnitTests;

// 424-390: a tool call into a deleted organization, project or view answers with the API's message, also where a tool
// takes a 404 for a missing item (a guard before a write, a lookup), and never reads or writes on. The MCP server offers
// no tool that deletes, restores or purges them (CatalogTests).
public sealed class DeletedTargetTests : IDisposable
{
    private const string Key = "exe.northwind.billing.prod";
    private const string Marker = "SECRET-MARKER-42";

    private const string ProjectMessage =
        "The project 'house.main' was deleted on 2026-12-01 08:00:00Z; it is restorable until 2026-12-31 08:00:00Z.";

    private const string ViewMessage =
        "The view 'staging' of the project 'house.main' was deleted on 2026-12-01 08:00:00Z; it is restorable until 2026-12-31 08:00:00Z.";

    private readonly McpTestHost _host = new();

    // set_configuration first checks that its annotation exists; that 404 is not "create it first with set_annotation".
    [Fact]
    public async Task AWriteIntoADeletedProject_AnswersProjectDeleted_ThroughTheAnnotationGuard()
    {
        _host.Api.Respond = _ => Deleted("ProjectDeleted", ProjectMessage);
        await using var client = await _host.ConnectAsync();

        var result = await client.CallAsync("set_configuration", new { organization = "house", project = "main", key = Key, content = new { retries = 3 } });

        result.IsError.ShouldBe(true);
        result.Text().ShouldBe($"Storyteller API answered 404 ProjectDeleted: {ProjectMessage}");
        result.Text().ShouldNotContain("set_annotation");
        var structured = result.Structured();
        structured.Value<int>("Status").ShouldBe(404);
        structured.Value<string>("ErrorCode").ShouldBe("ProjectDeleted");
        structured.Value<string>("Message").ShouldBe(ProjectMessage);
        structured.ToString().ShouldNotContain(Marker);
        _host.Api.Requests.ShouldHaveSingleItem().Method.ShouldBe(HttpMethod.Get);
    }

    // replace_template takes a 404 of its read for "no template yet" and would create one; the SDK leaves this 404 as
    // text, so the code is read from the body.
    [Fact]
    public async Task AWriteIntoADeletedView_AnswersViewDeleted_FromABodyLeftAsText()
    {
        _host.Api.Respond = _ => Deleted("ViewDeleted", ViewMessage);
        await using var client = await _host.ConnectAsync();

        var result = await client.CallAsync("replace_template", new { organization = "house", project = "main", annotationType = "sbt", content = new { retries = 3 }, view = "staging" });

        result.IsError.ShouldBe(true);
        result.Text().ShouldBe($"Storyteller API answered 404 ViewDeleted: {ViewMessage}");
        result.Text().ShouldNotContain(Marker);
        var request = _host.Api.Requests.ShouldHaveSingleItem();
        request.Method.ShouldBe(HttpMethod.Get);
        request.Uri.AbsolutePath.ShouldStartWith("/api/v1/house/main/staging/template/");
    }

    // A plain read, whose 404 the SDK leaves as text too.
    [Fact]
    public async Task ARead_AnswersProjectDeleted()
    {
        _host.Api.Respond = _ => Deleted("ProjectDeleted", ProjectMessage);
        await using var client = await _host.ConnectAsync();

        var result = await client.CallAsync("get_template", new { organization = "house", project = "main", annotationType = "sbt" });

        result.IsError.ShouldBe(true);
        result.Text().ShouldBe($"Storyteller API answered 404 ProjectDeleted: {ProjectMessage}");
    }

    [Fact]
    public async Task ListViews_AsksForNoDeletedViews()
    {
        _host.Api.Respond = _ => RecordingApiHandler.Json("""[{"Name":"default","IsRegistered":true}]""");
        await using var client = await _host.ConnectAsync();

        var result = await client.CallAsync("list_views", new { organization = "house", project = "main" });

        result.IsError.ShouldNotBe(true, result.Text());
        var request = _host.Api.Requests.ShouldHaveSingleItem();
        request.Uri.ToString().ShouldBe("https://api.test/api/v1/house/main/views");
        request.Uri.Query.ShouldNotContain("includeDeleted");
    }

    [Fact]
    public async Task ListViews_SaysThatDeletedViewsAreLeftOut()
    {
        await using var client = await _host.ConnectAsync();

        var tool = (await client.ListToolsAsync()).Single(tool => tool.Name == "list_views");

        tool.Description.ShouldNotBeNull().ShouldContain("Deleted views are left out");
        tool.Description.ShouldContain("ViewDeleted");
    }

    [Fact]
    public async Task ListViews_OfADeletedProject_AnswersProjectDeleted()
    {
        _host.Api.Respond = _ => Deleted("ProjectDeleted", ProjectMessage);
        await using var client = await _host.ConnectAsync();

        var result = await client.CallAsync("list_views", new { organization = "house", project = "main" });

        result.IsError.ShouldBe(true);
        result.Text().ShouldBe($"Storyteller API answered 404 ProjectDeleted: {ProjectMessage}");
    }

    public void Dispose()
    {
        _host.Dispose();
    }

    // The API's answer: the message and the code, and the notice in Details, which no tool result copies.
    private static HttpResponseMessage Deleted(string errorCode, string message)
    {
        var body = new JObject
        {
            ["Message"] = message,
            ["ErrorCode"] = errorCode,
            ["Details"] = new JObject { ["DeletedBy"] = new JObject { ["Name"] = Marker } },
        };

        return RecordingApiHandler.Json(body.ToString(), HttpStatusCode.NotFound);
    }
}
