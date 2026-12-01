using System.Net;
using System.Text.Json;

using _42.Platform.Exhibition.Apps.Shared.UnitTests.Support;

using Newtonsoft.Json.Linq;

namespace _42.Platform.Exhibition.Apps.Cad.UnitTests;

// LooneyCAD as it runs: its own Program in memory, over the stage of the data set at its baseline.
internal static class CadHost
{
    public const string App = "cad";

    // The one tenant, and the JobInstance of its worker, which the application reads as a second document.
    public const string AnvilLogistics = "exe.acme.cad.anvil-logistics";
    public const string Worker = "uxe.acme.cad.anvil-logistics.gravity-suspension-worker";

    // The annotations above the tenant whose configurations the tests change: the Application and the Department.
    public const string LooneyCad = "usg.acme.cad";
    public const string Department = "cnt.acme.anvil-logistics";

    public const string Simulations = $"/api/tenants/{AnvilLogistics}/{CadApp.SimulationsAction}";

    public static Task<ExhibitionAppHost> StartAsync(Action<ExhibitionAppHostOptions>? configure = null)
    {
        return ExhibitionAppHost.StartAsync<Program>(App, configure);
    }

    public static string SimulationsOf(string tenant)
    {
        return $"/api/tenants/{tenant}/{CadApp.SimulationsAction}";
    }

    // A JSON Patch of one replace, as the Director sends it.
    public static JArray Replace(string path, JToken value)
    {
        return [new JObject { ["op"] = "replace", ["path"] = path, ["value"] = value }];
    }

    // A JSON Patch that takes a member out of a document.
    public static JArray Remove(string path)
    {
        return [new JObject { ["op"] = "remove", ["path"] = path }];
    }

    // Changes a configuration on the stage and lets the idle interval pass, so the next request reads it.
    public static void Change(ExhibitionAppHost host, string key, string path, JToken value)
    {
        host.Stage.PatchConfiguration(key, Replace(path, value)).ShouldBeTrue($"The patch of {path} on {key} changed nothing.");
        host.Advance(ExhibitionAppHost.PastIdle);
    }

    // Drops a part of the tenant's catalog, which must be done, and answers its result.
    public static async Task<JsonElement> DropAsync(ExhibitionAppHost host, string part, Guid session)
    {
        var answer = await host.PostAsync(Simulations, new { part }, session);

        answer.Status.ShouldBe(HttpStatusCode.OK, answer.Text);
        answer.Json.GetProperty("outcome").GetString().ShouldBe("Done");
        answer.Json.GetProperty("result").GetProperty("part").GetString().ShouldBe(part);

        return answer.Json.GetProperty("result");
    }
}
