using System.Net;

using _42.Platform.Storyteller.Mcp.Authentication;
using _42.Platform.Storyteller.Mcp.Tools;
using _42.Platform.Storyteller.Mcp.UnitTests.Support;

using ModelContextProtocol.Client;

using Newtonsoft.Json.Linq;

namespace _42.Platform.Storyteller.Mcp.UnitTests;

// 424-335: under ReadOnlyWithoutConsent the list offers the read-only tools, the writes a consent can cover and
// request_write_access; the API decides each write, and what no consent ever allows is refused before it gets there.
public class WriteConsentTests
{
    private const string AdminUi = "https://app.test";

    private const string WaitingRequest =
        """{"Request":{"Code":"482-915-037","Organization":"house","Project":"main","ActorId":"mcp","ClientId":"client_01","ExpiresAt":"2026-12-28T10:15:00Z"}}""";

    private static readonly string[] NeverAllowed =
    [
        "create_machine", "reset_machine", "delete_machine", "set_machine_federation_rules", "set_machine_authentication_policy",
        "purge_annotation", "purge_key_values", "restore_key_values", "protect_key_values", "set_key_value_policy",
        "delete_template", "delete_schema",
    ];

    [Fact]
    public async Task TheList_HasTheReadsTheConsentableWritesAndTheRequest()
    {
        using var host = Host(StorytellerToken.ReadOnlyWithoutConsent, StorytellerToken.NoSecretReveal);
        await using var client = await host.ConnectAsync();

        var tools = await client.ListToolsAsync(cancellationToken: TestContext.Current.CancellationToken);
        var names = tools.Select(tool => tool.Name).ToList();

        WriteConsentToolSet.Writes.ShouldBeSubsetOf(names);
        names.ShouldContain(WriteConsentToolSet.RequestWriteAccess);
        names.ShouldContain("list_projects");
        names.ShouldNotContain(name => NeverAllowed.Contains(name));
        tools.Where(tool => tool.ProtocolTool.Annotations!.ReadOnlyHint != true).Select(tool => tool.Name)
            .ShouldBe([.. WriteConsentToolSet.Writes, WriteConsentToolSet.RequestWriteAccess], ignoreOrder: true);
    }

    // An app that may write, or that may only read, has nothing to ask for; ReadOnly wins next to the other one.
    [Theory]
    [InlineData]
    [InlineData(StorytellerToken.NoSecretReveal)]
    [InlineData(StorytellerToken.ReadOnly)]
    [InlineData(StorytellerToken.ReadOnly, StorytellerToken.ReadOnlyWithoutConsent)]
    public async Task TheRequest_IsHiddenFromAnAppWithNothingToAskFor(params string[] restrictions)
    {
        using var host = Host(restrictions);
        await using var client = await host.ConnectAsync();

        var names = (await client.ListToolsAsync(cancellationToken: TestContext.Current.CancellationToken)).Select(tool => tool.Name).ToList();

        names.ShouldNotContain(WriteConsentToolSet.RequestWriteAccess);
        names.Contains("set_annotation").ShouldBe(!restrictions.Contains(StorytellerToken.ReadOnly));
    }

    // Without a token nobody knows the restriction: the list keeps everything but the secret tools.
    [Fact]
    public async Task TheRequest_IsListedAfterAFailedExchange()
    {
        using var host = Host();
        host.Tokens.Failure = new StorytellerSignInUnavailableException();
        await using var client = await host.ConnectAsync();

        var names = (await client.ListToolsAsync(cancellationToken: TestContext.Current.CancellationToken)).Select(tool => tool.Name);

        names.ShouldContain(WriteConsentToolSet.RequestWriteAccess);
    }

    [Fact]
    public async Task ReadOnlyNextToIt_RefusesTheWriteInTheServer()
    {
        using var host = Host(StorytellerToken.ReadOnly, StorytellerToken.ReadOnlyWithoutConsent);
        await using var client = await host.ConnectAsync();

        var result = await client.CallAsync("delete_configuration", new { organization = "house", project = "main", key = "sbt.northwind" });

        result.Text().ShouldBe(ApiErrors.ActorReadOnlyMessage);
        host.Api.Requests.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("create_machine")]
    [InlineData("delete_template")]
    [InlineData("purge_annotation")]
    [InlineData("set_key_value_policy")]
    public async Task WhatNoConsentAllows_IsRefusedWithoutReachingTheApi(string tool)
    {
        using var host = Host(StorytellerToken.ReadOnlyWithoutConsent, StorytellerToken.NoSecretReveal);
        await using var client = await host.ConnectAsync();

        var result = await client.CallAsync(tool, new { organization = "house", project = "main", key = "sbt.northwind", id = "m-1", scopes = new[] { "ConfigurationRead" } });

        result.IsError.ShouldBe(true);
        result.Text().ShouldBe(ApiErrors.WriteConsentNotEnoughMessage);
        result.StructuredContent!.Value.GetProperty("ErrorCode").GetString().ShouldBe("WriteConsentNotEnough");
        host.Api.Requests.ShouldBeEmpty();
        host.Logs.Entries.ShouldContain(entry => entry.Contains($"Tool {tool}: refused, no write consent of the person can cover it (ReadOnlyWithoutConsent).", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AWriteWithoutAConsent_SaysHowToAskForOne_AndKeepsTheToken()
    {
        using var host = Host(StorytellerToken.ReadOnlyWithoutConsent, StorytellerToken.NoSecretReveal);
        host.Api.Respond = _ => RecordingApiHandler.Json("""{"Message":"api text","Hint":"api hint","ErrorCode":"WriteConsentRequired"}""", HttpStatusCode.Forbidden);
        await using var client = await host.ConnectAsync();

        var result = await client.CallAsync("delete_configuration", new { organization = "house", project = "main", key = "sbt.northwind" });

        result.IsError.ShouldBe(true);
        result.Text().ShouldBe($"Storyteller API answered 403 WriteConsentRequired: {ApiErrors.WriteConsentRequiredMessage}");
        result.Text().ShouldContain(WriteConsentToolSet.RequestWriteAccess);
        host.Api.Requests.ShouldHaveSingleItem().Method.ShouldBe(HttpMethod.Delete);
        host.Tokens.Forgotten.ShouldBeEmpty();
    }

    // The same call after the approval: the same token, and the API lets it pass.
    [Fact]
    public async Task AWriteWithAConsent_ReachesTheApi()
    {
        using var host = Host(StorytellerToken.ReadOnlyWithoutConsent, StorytellerToken.NoSecretReveal);
        host.Api.Respond = _ => new HttpResponseMessage(HttpStatusCode.OK);
        await using var client = await host.ConnectAsync();

        var result = await client.CallAsync("delete_configuration", new { organization = "house", project = "main", key = "sbt.northwind" });

        result.IsError.ShouldNotBe(true, result.Text());
        host.Api.Requests.ShouldHaveSingleItem().Method.ShouldBe(HttpMethod.Delete);
    }

    [Fact]
    public async Task TheRequest_AnswersTheCodeAndTheLinkForThePerson()
    {
        using var host = Host(StorytellerToken.ReadOnlyWithoutConsent, StorytellerToken.NoSecretReveal);
        host.Api.Respond = _ => RecordingApiHandler.Json(WaitingRequest);
        await using var client = await host.ConnectAsync();

        var result = await client.CallAsync(WriteConsentToolSet.RequestWriteAccess, new { organization = "house", project = "main" });

        result.IsError.ShouldNotBe(true, result.Text());
        var request = host.Api.Requests.ShouldHaveSingleItem();
        request.Method.ShouldBe(HttpMethod.Post);
        request.Uri!.AbsolutePath.ShouldEndWith("/v1/access/account/write-consents");
        JToken.DeepEquals(JObject.Parse(request.Body!), JObject.Parse("""{"Organization":"house","Project":"main"}""")).ShouldBeTrue(request.Body);

        var content = result.Structured();
        ((string?)content["Code"]).ShouldBe("482-915-037");
        ((string?)content["ApproveUrl"]).ShouldBe($"{AdminUi}/account/ai-apps?code=482-915-037");
        ((string?)content["ClientId"]).ShouldBe("client_01");
        content.Properties().Select(property => property.Name).ShouldBe(["Code", "ApproveUrl", "ExpiresAt", "Organization", "Project", "ClientId"], ignoreOrder: true);
        result.Text().ShouldStartWith("Nothing is allowed yet. Show the person the code 482-915-037 and the link ApproveUrl");
        result.Text().ShouldContain(AdminUi);
        result.Text().ShouldContain(WriteConsentTools.OnlyThePerson);
    }

    // Mcp:AdminUiUrl is optional: the image is deployed without the template that sets it.
    [Fact]
    public async Task TheRequest_WithoutTheAdminUisAddress_AnswersTheCodeAndThePage()
    {
        using var host = new McpTestHost();
        host.Tokens.Restrictions = Restrictions(StorytellerToken.ReadOnlyWithoutConsent, StorytellerToken.NoSecretReveal);
        host.Api.Respond = _ => RecordingApiHandler.Json(WaitingRequest);
        await using var client = await host.ConnectAsync();

        var result = await client.CallAsync(WriteConsentToolSet.RequestWriteAccess, new { organization = "house", project = "main" });

        result.IsError.ShouldNotBe(true, result.Text());
        result.Structured().ContainsKey("ApproveUrl").ShouldBeFalse();
        result.Text().ShouldContain("enter it in the admin UI of this deployment, on the page /account/ai-apps");
        result.Text().ShouldContain(WriteConsentTools.OnlyThePerson);
    }

    [Fact]
    public async Task TheRequest_WhileAConsentHolds_SaysUntilWhen()
    {
        using var host = Host(StorytellerToken.ReadOnlyWithoutConsent, StorytellerToken.NoSecretReveal);
        host.Api.Respond = _ => RecordingApiHandler.Json(
            """{"Consent":{"Id":"wcn.1","Organization":"house","Project":"main","ActorId":"mcp","ClientId":"client_01","GivenAt":"2026-12-28T10:00:00Z","ExpiresAt":"2026-12-29T12:00:00+02:00"}}""");
        await using var client = await host.ConnectAsync();

        var result = await client.CallAsync(WriteConsentToolSet.RequestWriteAccess, new { organization = "house", project = "main" });

        result.IsError.ShouldNotBe(true, result.Text());
        result.Text().ShouldStartWith("The person already lets this app write in house.main until 2026-12-29 10:00 UTC: make the change.");
        result.Structured().Properties().Select(property => property.Name).ShouldBe(["Organization", "Project", "ClientId", "AllowedUntil"], ignoreOrder: true);
    }

    // A role that is too low: asking the person would not help, and the API says so.
    [Fact]
    public async Task TheRequest_RefusedByTheApi_IsAnError()
    {
        using var host = Host(StorytellerToken.ReadOnlyWithoutConsent, StorytellerToken.NoSecretReveal);
        host.Api.Respond = _ => RecordingApiHandler.Json("""{"Message":"The Contributor role is needed.","ErrorCode":"AccessDenied"}""", HttpStatusCode.Forbidden);
        await using var client = await host.ConnectAsync();

        var result = await client.CallAsync(WriteConsentToolSet.RequestWriteAccess, new { organization = "house", project = "main" });

        result.IsError.ShouldBe(true);
        result.Text().ShouldBe("Storyteller API answered 403 AccessDenied: The Contributor role is needed.");
    }

    // The code is for the person's eyes; the log has no use for it.
    [Fact]
    public async Task TheCode_IsNotLogged()
    {
        using var host = Host(StorytellerToken.ReadOnlyWithoutConsent, StorytellerToken.NoSecretReveal);
        host.Api.Respond = _ => RecordingApiHandler.Json(WaitingRequest);
        await using var client = await host.ConnectAsync();

        await client.CallAsync(WriteConsentToolSet.RequestWriteAccess, new { organization = "house", project = "main" });

        host.Logs.Entries.ShouldNotContain(entry => entry.Contains("482-915-037", StringComparison.Ordinal));
    }

    private static McpTestHost Host(params string[] restrictions)
    {
        var host = new McpTestHost(new Dictionary<string, string?> { ["Mcp:AdminUiUrl"] = AdminUi });
        host.Tokens.Restrictions = Restrictions(restrictions);
        return host;
    }

    private static HashSet<string> Restrictions(params string[] restrictions)
    {
        return new HashSet<string>(restrictions, StringComparer.Ordinal);
    }
}
