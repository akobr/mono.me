using System.Net;

using _42.Platform.Storyteller.Mcp.Tools;
using _42.Platform.Storyteller.Mcp.UnitTests.Support;

using Newtonsoft.Json.Linq;

namespace _42.Platform.Storyteller.Mcp.UnitTests;

// 424-458 through the host and the SDK: what the API says when the deployment turned a feature off, or the plan of the
// organization doesn't include it, reaches the assistant from every tool that can get it, and the tool names the code.
public sealed class FeatureRefusalToolTests : IDisposable
{
    private readonly McpTestHost _host = new(new Dictionary<string, string?> { ["Mcp:SecretTools:Enabled"] = "true" });

    [Theory]
    [InlineData("create_machine", ApiErrors.FeatureNotOfferedCode)]
    [InlineData("create_machine", ApiErrors.FeatureNotInPlanCode)]
    [InlineData("reset_machine", ApiErrors.FeatureNotOfferedCode)]
    [InlineData("set_machine_authentication_policy", ApiErrors.FeatureNotOfferedCode)]
    [InlineData("set_machine_authentication_policy", ApiErrors.FeatureNotInPlanCode)]
    [InlineData("set_key_value", ApiErrors.FeatureNotOfferedCode)]
    [InlineData("set_key_value", ApiErrors.FeatureNotInPlanCode)]
    [InlineData("protect_key_values", ApiErrors.FeatureNotOfferedCode)]
    [InlineData("protect_key_values", ApiErrors.FeatureNotInPlanCode)]
    [InlineData("set_key_value_policy", ApiErrors.FeatureNotOfferedCode)]
    [InlineData("set_key_value_policy", ApiErrors.FeatureNotInPlanCode)]
    [InlineData("reveal_key_value", ApiErrors.FeatureNotOfferedCode)]
    [InlineData("get_resolved_configuration", ApiErrors.FeatureNotOfferedCode)]
    public async Task ARefusalOfTheApi_ReachesTheAssistantWithTheHint(string tool, string code)
    {
        const string message = "The API says which feature, and why.";
        var hint = code == ApiErrors.FeatureNotOfferedCode ? ApiErrors.FeatureNotOfferedHint : ApiErrors.FeatureNotInPlanHint;
        _host.Api.Respond = request => request.Method == HttpMethod.Get && tool == "reset_machine"
            ? RecordingApiHandler.Json("""{"Id":"m-1","CredentialKind":"ApiKey"}""")
            : RecordingApiHandler.Json(new JObject { ["Message"] = message, ["ErrorCode"] = code }.ToString(), HttpStatusCode.Conflict);
        await using var client = await _host.ConnectAsync();

        var result = await client.CallAsync(tool, Arguments(tool));

        result.IsError.ShouldBe(true);
        result.Text().ShouldBe($"Storyteller API answered 409 {code}: {message} Hint: {hint}");
        (await client.ListToolsAsync()).Single(listed => listed.Name == tool).Description.ShouldContain(code);
    }

    [Fact]
    public async Task GetOrganizationFeatures_NamesTheRefusalsItExplains()
    {
        await using var client = await _host.ConnectAsync();

        var description = (await client.ListToolsAsync()).Single(tool => tool.Name == "get_organization_features").Description;

        description.ShouldContain(ApiErrors.FeatureNotOfferedCode);
        description.ShouldContain(ApiErrors.FeatureNotInPlanCode);
    }

    public void Dispose()
    {
        _host.Dispose();
    }

    private static object Arguments(string tool)
    {
        return tool switch
        {
            "create_machine" => new { organization = "house", project = "main", scopes = new[] { "ConfigurationRead" }, credentialKind = "ClientCredentials" },
            "reset_machine" => new { organization = "house", project = "main", id = "m-1" },
            "set_machine_authentication_policy" => new { organization = "house", project = "main", enabledCredentialKinds = new[] { "ApiKey", "Federated" } },
            "set_key_value" => new { organization = "house", project = "main", key = "db.password", value = "s3cret", protection = "Hsm" },
            "protect_key_values" => new { organization = "house", project = "main", keys = new[] { "db.password" }, protection = "Hsm" },
            "set_key_value_policy" => new { organization = "house", project = "main", allowedProtections = new[] { "Standard", "Hsm" } },
            "reveal_key_value" => new { organization = "house", project = "main", key = "db.password" },
            _ => new { organization = "house", project = "main", key = "sbt.northwind" },
        };
    }
}
