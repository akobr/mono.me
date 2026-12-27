using System.Net;

using _42.Platform.Storyteller.Mcp.Tools;
using _42.Platform.Storyteller.Mcp.UnitTests.Support;

using Newtonsoft.Json.Linq;

namespace _42.Platform.Storyteller.Mcp.UnitTests;

// The discovery tools through the host, the SDK and a recording API: the settings of each project reach the assistant as
// the API returns them, so it can talk in the project's type names, and so does what the organization can use.
public sealed class DiscoveryToolsTests : IDisposable
{
    private const string ProjectsJson =
        """
        [
          {
            "Key": "house.main",
            "Role": "Administrator",
            "Description": "The CRM of the house.",
            "Settings": {
              "Types": {
                "rst": { "Label": "Solution", "Plural": "Solutions", "Color": "pink", "Icon": "i-lucide-building-2" },
                "exe": { "Label": "Job" }
              },
              "DefaultTimeZone": "Europe/Prague",
              "DateFormat": "dd.mm.yyyy",
              "Version": 3,
              "Modified": { "At": "2026-11-15T08:00:00+00:00", "By": { "Kind": "Account", "Id": "user-1", "Name": "Ada" } }
            }
          },
          {
            "Key": "house.lab",
            "Role": "Reader",
            "Settings": { "Types": {}, "Version": 0 }
          }
        ]
        """;

    private const string FeaturesJson =
        """
        {
          "Organization": "house",
          "Type": "Commercial",
          "Plan": { "State": "Current", "Name": "CommercialBusiness", "Title": "Business", "ExpiresAt": "2027-12-31T00:00:00+00:00" },
          "Features": [
            { "Name": "Hsm", "State": "Available", "IsAddOn": true, "ExpiresAt": "2027-03-01T00:00:00+00:00" },
            { "Name": "Sso", "State": "SomethingNew", "IsAddOn": false }
          ],
          "MachineCredentialKinds": [
            { "Name": "ApiKey", "State": "Available", "IsAddOn": false },
            { "Name": "Federated", "State": "NotInPlan", "IsAddOn": false, "WorksUntil": "2027-02-25T00:00:00+00:00" }
          ],
          "SecretProtections": [ { "Name": "Hyok", "State": "NotOffered", "IsAddOn": false } ]
        }
        """;

    private readonly McpTestHost _host = new();

    [Fact]
    public async Task ListProjects_ReturnsTheSettingsOfEachProject()
    {
        _host.Api.Respond = _ => RecordingApiHandler.Json(ProjectsJson);
        await using var client = await _host.ConnectAsync();

        var result = await client.CallAsync("list_projects");

        result.IsError.ShouldNotBe(true, result.Text());
        var request = _host.Api.Requests.ShouldHaveSingleItem();
        request.Method.ShouldBe(HttpMethod.Get);
        request.Uri.ToString().ShouldBe("https://api.test/api/v1/access/projects");

        var items = result.Structured()["Items"].ShouldBeOfType<JArray>();
        items.Count.ShouldBe(2);

        var main = (JObject)items[0];
        main.Value<string>("Key").ShouldBe("house.main");
        main.Value<string>("Role").ShouldBe("Administrator");
        var settings = main["Settings"].ShouldBeOfType<JObject>();
        JToken.DeepEquals(
                settings["Types"]!["rst"],
                JObject.Parse("""{ "Label": "Solution", "Plural": "Solutions", "Color": "pink", "Icon": "i-lucide-building-2" }"""))
            .ShouldBeTrue(settings.ToString());
        JToken.DeepEquals(settings["Types"]!["exe"], JObject.Parse("""{ "Label": "Job" }""")).ShouldBeTrue(settings.ToString());
        settings.Value<string>("DefaultTimeZone").ShouldBe("Europe/Prague");
        settings.Value<string>("DateFormat").ShouldBe("dd.mm.yyyy");
        settings.Value<long>("Version").ShouldBe(3);
        settings["Modified"]!["By"]!.Value<string>("Name").ShouldBe("Ada");

        // never set: no types, no time zone (UTC) and no date format (yyyy-mm-dd)
        var lab = (JObject)items[1];
        lab.Value<string>("Key").ShouldBe("house.lab");
        var defaults = lab["Settings"].ShouldBeOfType<JObject>();
        defaults["Types"].ShouldBeOfType<JObject>().Count.ShouldBe(0);
        defaults["DefaultTimeZone"].ShouldBeNull();
        defaults["DateFormat"].ShouldBeNull();
        defaults["Modified"].ShouldBeNull();
        var version = defaults["Version"].ShouldNotBeNull();
        version.Type.ShouldBe(JTokenType.Integer);
        version.Value<long>().ShouldBe(0);

        result.Text().ShouldContain("\"Label\":\"Solution\"");
    }

    [Fact]
    public async Task ListProjects_TellsTheAssistantToTalkInTheTypeNames()
    {
        await using var client = await _host.ConnectAsync();

        var tool = (await client.ListToolsAsync()).Single(tool => tool.Name == "list_projects");

        tool.Description.ShouldNotBeNull();
        tool.Description.ShouldContain("Settings");
        tool.Description.ShouldContain("DefaultTimeZone");
        tool.Description.ShouldContain("DateFormat");
        tool.Description.ShouldContain("type codes");
        tool.ProtocolTool.Annotations!.ReadOnlyHint.ShouldBe(true);
        client.ServerInstructions.ShouldNotBeNull().ShouldContain("Settings.Types of list_projects");
    }

    // Asked by the project: a member of one project has no role on the organization itself.
    [Fact]
    public async Task GetOrganizationFeatures_ReturnsWhatTheApiSays_ForTheKeyOfTheProject()
    {
        _host.Api.Respond = _ => RecordingApiHandler.Json(FeaturesJson);
        await using var client = await _host.ConnectAsync();

        var result = await client.CallAsync("get_organization_features", new { organization = "house", project = "main" });

        result.IsError.ShouldNotBe(true, result.Text());
        var request = _host.Api.Requests.ShouldHaveSingleItem();
        request.Method.ShouldBe(HttpMethod.Get);
        request.Uri.ToString().ShouldBe("https://api.test/api/v1/access/points/house.main/features");

        var features = result.Structured();
        features.Value<string>("Type").ShouldBe("Commercial");
        features["Plan"]!.Value<string>("Title").ShouldBe("Business");
        features["Features"]![0]!.Value<bool>("IsAddOn").ShouldBeTrue();
        features["Features"]![1]!.Value<string>("State").ShouldBe("SomethingNew");
        features["MachineCredentialKinds"]![1]!.Value<string>("State").ShouldBe("NotInPlan");
        features["MachineCredentialKinds"]![1]!.Value<DateTime>("WorksUntil").ToUniversalTime().ShouldBe(new DateTime(2027, 2, 25, 0, 0, 0, DateTimeKind.Utc));
        features["SecretProtections"]![0]!.Value<string>("State").ShouldBe("NotOffered");
        features["SecretProtections"]![0]!["WorksUntil"].ShouldBeNull();
    }

    [Fact]
    public async Task GetOrganizationFeatures_OfAnOlderApi_SaysThatNothingIsKnownToBeMissing()
    {
        _host.Api.Respond = _ => new HttpResponseMessage(HttpStatusCode.NotFound);
        await using var client = await _host.ConnectAsync();

        var result = await client.CallAsync("get_organization_features", new { organization = "house", project = "main" });

        result.IsError.ShouldBe(true);
        result.Text().ShouldBe(DiscoveryTools.UnknownFeaturesMessage);
        result.Structured().Value<int>("Status").ShouldBe(404);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, "The organization 'house' doesn't exist.", "Storyteller API answered 404: The organization 'house' doesn't exist.")]
    [InlineData(HttpStatusCode.InternalServerError, "Cosmos said no.", "Storyteller API answered 500: " + ApiErrors.ServerMessage)]
    public async Task GetOrganizationFeatures_AnyOtherFailure_IsTheApisError(HttpStatusCode status, string message, string text)
    {
        _host.Api.Respond = _ => RecordingApiHandler.Json(new JObject { ["Message"] = message }.ToString(), status);
        await using var client = await _host.ConnectAsync();

        var result = await client.CallAsync("get_organization_features", new { organization = "house", project = "main" });

        result.IsError.ShouldBe(true);
        result.Text().ShouldBe(text);
    }

    public void Dispose()
    {
        _host.Dispose();
    }
}
