using System.Net;
using System.Text.Json;

using _42.Platform.Exhibition.Apps.Shared.UnitTests.Support;

using Newtonsoft.Json.Linq;

namespace _42.Platform.Exhibition.Apps.Cad.UnitTests;

// POST /api/tenants/{key}/simulations: a part of the tenant's catalog is dropped off a ledge. The worker of the
// tenant's JobInstance holds it or not, for as long as the Department's gravity delay says, and the gravity of the
// Application decides whether it falls afterwards. Every case here is made by a change of a configuration on the stage.
public class SimulationTests
{
    private const string CelShaded = """{"style":"cel-shaded","outlines":true,"speedLines":true}""";

    // The example of the contract: the first drop of a visitor, at the baseline of the stage.
    [Fact]
    public async Task AnAnvil_HangsForThreeSeconds_AndDriftsOff_BecauseGravityIsZero()
    {
        await using var host = await CadHost.StartAsync();

        var answer = await host.PostAsync(CadHost.Simulations, new { part = "anvil-1t" }, Guid.NewGuid());

        var result = $$"""{"part":"anvil-1t","kind":"anvil","weightKg":1000,"suspended":true,"hangTimeMs":3000,"falls":false,"drawing":{{CelShaded}},"verdict":"{{LedgeSimulation.HeldThenDrifted}}"}""";

        answer.Status.ShouldBe(HttpStatusCode.OK);
        answer.Text.ShouldBe(
            $$"""{"outcome":"Done","result":{{result}},"state":{"startedAt":"2026-12-01T10:00:00Z","simulations":[{{result}}]},"now":"2026-12-01T10:00:00Z"}""");
    }

    // The worker scans for anvils, pianos, safes and boulders of 100 kg and more. The boulder of the catalog is
    // dehydrated: the right kind, and far too light.
    [Theory]
    [InlineData("anvil-1t", "anvil", 1_000, true)]
    [InlineData("anvil-10t", "anvil", 10_000, true)]
    [InlineData("anvil-100t", "anvil", 100_000, true)]
    [InlineData("grand-piano", "piano", 480, true)]
    [InlineData("safe", "safe", 900, true)]
    [InlineData("dehydrated-boulder", "boulder", 2, false)]
    public async Task AtTheBaseline_TheWorkerHoldsEveryHeavyPart_AndNothingFalls(string part, string kind, int weightKg, bool suspended)
    {
        await using var host = await CadHost.StartAsync();

        var result = await CadHost.DropAsync(host, part, Guid.NewGuid());

        result.GetProperty("kind").GetString().ShouldBe(kind);
        result.GetProperty("weightKg").GetInt32().ShouldBe(weightKg);
        result.GetProperty("suspended").GetBoolean().ShouldBe(suspended);
        result.GetProperty("hangTimeMs").GetInt32().ShouldBe(suspended ? 3000 : 0);
        result.GetProperty("falls").GetBoolean().ShouldBeFalse();
        JsonValues.Has(result, "fallMs").ShouldBeFalse();
        result.GetProperty("drawing").GetRawText().ShouldBe(CelShaded);
        result.GetProperty("verdict").GetString().ShouldBe(suspended ? LedgeSimulation.HeldThenDrifted : LedgeSimulation.DriftedAtOnce);
    }

    // The scenario "hang-time": the delay of the Department reaches the JobInstance through its binding, and the
    // anvil hangs for eight seconds. A part that the worker does not hold has no hang time to change.
    [Fact]
    public async Task TheHangTime_FollowsTheGravityDelayOfTheDepartment()
    {
        await using var host = await CadHost.StartAsync();
        var session = Guid.NewGuid();
        (await CadHost.DropAsync(host, "anvil-1t", session)).GetProperty("hangTimeMs").GetInt32().ShouldBe(3000);

        CadHost.Change(host, CadHost.Department, "/physics/gravityDelayMs", 8000);
        var anvil = await CadHost.DropAsync(host, "anvil-1t", session);
        var boulder = await CadHost.DropAsync(host, "dehydrated-boulder", session);
        var settings = (await host.TenantAsync(CadHost.AnvilLogistics)).GetProperty("settings");

        anvil.GetProperty("suspended").GetBoolean().ShouldBeTrue();
        anvil.GetProperty("hangTimeMs").GetInt32().ShouldBe(8000);
        anvil.GetProperty("falls").GetBoolean().ShouldBeFalse();
        anvil.GetProperty("verdict").GetString().ShouldBe(LedgeSimulation.HeldThenDrifted);
        boulder.GetProperty("hangTimeMs").GetInt32().ShouldBe(0);
        settings.GetProperty("physics").GetProperty("gravityDelayMs").GetInt32().ShouldBe(8000);
        settings.GetProperty("job").GetProperty("suspend").GetProperty("hangTimeMs").GetInt32().ShouldBe(8000);

        CadHost.Change(host, CadHost.Department, "/physics/gravityDelayMs", 3000);
        (await CadHost.DropAsync(host, "anvil-1t", session)).GetProperty("hangTimeMs").GetInt32().ShouldBe(3000);
    }

    // The scenario "gravity-on": with the 9.81 of the Solution on the Application, a part falls after the worker let
    // go, and at once when the worker never held it. From 20 meters that takes two seconds.
    [Fact]
    public async Task WithGravity_APartFalls_AfterTheWorkerLetGoOrAtOnce()
    {
        await using var host = await CadHost.StartAsync();
        var session = Guid.NewGuid();

        CadHost.Change(host, CadHost.LooneyCad, "/cad/simulation/gravity", 9.81);
        var anvil = await CadHost.DropAsync(host, "anvil-10t", session);
        var boulder = await CadHost.DropAsync(host, "dehydrated-boulder", session);

        anvil.GetRawText().ShouldBe(
            $$"""{"part":"anvil-10t","kind":"anvil","weightKg":10000,"suspended":true,"hangTimeMs":3000,"falls":true,"fallMs":2019,"drawing":{{CelShaded}},"verdict":"{{LedgeSimulation.HeldThenFell}}"}""");
        boulder.GetRawText().ShouldBe(
            $$"""{"part":"dehydrated-boulder","kind":"boulder","weightKg":2,"suspended":false,"hangTimeMs":0,"falls":true,"fallMs":2019,"drawing":{{CelShaded}},"verdict":"{{LedgeSimulation.FellAtOnce}}"}""");

        // Back at zero, the same parts drift off again, and a fall has no duration.
        CadHost.Change(host, CadHost.LooneyCad, "/cad/simulation/gravity", 0);
        var drifting = await CadHost.DropAsync(host, "anvil-10t", session);

        drifting.GetProperty("falls").GetBoolean().ShouldBeFalse();
        JsonValues.Has(drifting, "fallMs").ShouldBeFalse();
        drifting.GetProperty("verdict").GetString().ShouldBe(LedgeSimulation.HeldThenDrifted);
    }

    // The moon, the earth and Jupiter: the stronger the gravity, the shorter the fall.
    [Theory]
    [InlineData(1.62, 4969)]
    [InlineData(9.81, 2019)]
    [InlineData(24.79, 1270)]
    [InlineData(40, 1000)]
    public async Task TheFall_TakesAsLongAsTheGravityOfTheApplicationSays(double gravity, int fallMs)
    {
        await using var host = await CadHost.StartAsync();

        CadHost.Change(host, CadHost.LooneyCad, "/cad/simulation/gravity", gravity);
        var result = await CadHost.DropAsync(host, "grand-piano", Guid.NewGuid());

        result.GetProperty("falls").GetBoolean().ShouldBeTrue();
        result.GetProperty("fallMs").GetInt32().ShouldBe(fallMs);
    }

    // job.scan.minWeightKg of the JobInstance itself: a worker that bothers from five tons leaves the small anvil,
    // the piano and the safe alone; one that bothers from a kilogram also holds the dehydrated boulder.
    [Fact]
    public async Task TheWorker_HoldsWhatWeighsAtLeastItsMinimum()
    {
        await using var host = await CadHost.StartAsync();
        var session = Guid.NewGuid();

        CadHost.Change(host, CadHost.Worker, "/job/scan/minWeightKg", 5000);
        (await SuspendedAsync(host, session, "anvil-1t", "anvil-10t", "anvil-100t", "grand-piano", "safe", "dehydrated-boulder"))
            .ShouldBe([false, true, true, false, false, false]);
        (await host.TenantAsync(CadHost.AnvilLogistics)).GetProperty("settings").GetProperty("job").GetProperty("scan").GetProperty("minWeightKg").GetInt32().ShouldBe(5000);

        // Exactly the minimum is enough.
        CadHost.Change(host, CadHost.Worker, "/job/scan/minWeightKg", 1000);
        (await SuspendedAsync(host, session, "anvil-1t", "safe")).ShouldBe([true, false]);

        CadHost.Change(host, CadHost.Worker, "/job/scan/minWeightKg", 1);
        (await SuspendedAsync(host, session, "anvil-1t", "grand-piano", "safe", "dehydrated-boulder")).ShouldBe([true, true, true, true]);
    }

    // job.scan.objects of the JobInstance: a worker that scans for anvils only lets a piano go, however heavy.
    [Fact]
    public async Task TheWorker_HoldsOnlyTheKindsItScansFor()
    {
        await using var host = await CadHost.StartAsync();
        var session = Guid.NewGuid();

        CadHost.Change(host, CadHost.Worker, "/job/scan/objects", new JArray("anvil"));
        var piano = await CadHost.DropAsync(host, "grand-piano", session);

        piano.GetProperty("suspended").GetBoolean().ShouldBeFalse();
        piano.GetProperty("hangTimeMs").GetInt32().ShouldBe(0);
        piano.GetProperty("verdict").GetString().ShouldBe(LedgeSimulation.DriftedAtOnce);
        (await SuspendedAsync(host, session, "anvil-1t", "safe", "dehydrated-boulder")).ShouldBe([true, false, false]);
        (await host.TenantAsync(CadHost.AnvilLogistics)).GetProperty("settings").GetProperty("job").GetProperty("scan").GetProperty("objects").GetRawText().ShouldBe("""["anvil"]""");
    }

    // The drawing of a result is cad.rendering of the tenant: the Application's style, outlines and speed lines.
    [Fact]
    public async Task TheDrawing_FollowsTheRenderingOfTheApplication()
    {
        await using var host = await CadHost.StartAsync();
        var session = Guid.NewGuid();

        host.Stage.PatchConfiguration(CadHost.LooneyCad, CadHost.Replace("/cad/rendering/style", "blueprint"));
        host.Stage.PatchConfiguration(CadHost.LooneyCad, CadHost.Replace("/cad/rendering/outlines", false));
        CadHost.Change(host, CadHost.LooneyCad, "/cad/rendering/speedLines", false);

        var result = await CadHost.DropAsync(host, "safe", session);

        result.GetProperty("drawing").GetRawText().ShouldBe("""{"style":"blueprint","outlines":false,"speedLines":false}""");
    }

    // The catalog is the configuration's, the table of kinds and weights the application's. A part that the AppUsage
    // adds to its catalog can be dropped at once; the table does not know it, so it is light and of no kind.
    [Fact]
    public async Task APartThatOnlyTheConfigurationKnows_IsLight_AndOfTheKindOther()
    {
        await using var host = await CadHost.StartAsync();
        var session = Guid.NewGuid();
        (await host.PostAsync(CadHost.Simulations, new { part = "rubber-chicken" }, session)).Status.ShouldBe(HttpStatusCode.BadRequest);

        CadHost.Change(host, CadHost.AnvilLogistics, "/cad/catalogParts", new JArray("anvil-100t", "rubber-chicken"));
        var result = await CadHost.DropAsync(host, "rubber-chicken", session);

        result.GetRawText().ShouldBe(
            $$"""{"part":"rubber-chicken","kind":"other","weightKg":1,"suspended":false,"hangTimeMs":0,"falls":false,"drawing":{{CelShaded}},"verdict":"{{LedgeSimulation.DriftedAtOnce}}"}""");
        (await host.TenantAsync(CadHost.AnvilLogistics)).GetProperty("settings").GetProperty("catalogParts").EnumerateArray().Select(part => part.GetString())
            .ShouldBe(["anvil-1t", "anvil-10t", "grand-piano", "safe", "dehydrated-boulder", "anvil-100t", "rubber-chicken"]);
    }

    // A rendering without a style is drawn without one: the member is absent, in the result and in the state.
    [Fact]
    public async Task ADrawingWithoutAStyle_HasNone()
    {
        await using var host = await CadHost.StartAsync();

        host.Stage.PatchConfiguration(CadHost.LooneyCad, CadHost.Remove("/cad/rendering/style")).ShouldBeTrue();
        host.Advance(ExhibitionAppHost.PastIdle);
        var answer = await host.PostAsync(CadHost.Simulations, new { part = "safe" }, Guid.NewGuid());

        answer.Json.GetProperty("result").GetProperty("drawing").GetRawText().ShouldBe("""{"outlines":true,"speedLines":true}""");
        answer.Json.GetProperty("state").GetProperty("simulations")[0].GetProperty("drawing").GetRawText().ShouldBe("""{"outlines":true,"speedLines":true}""");
    }

    // A worker whose hang time the platform left as a binding holds the part, and lets go at once.
    [Fact]
    public async Task AWorkerWithoutAHangTime_HoldsForNoTime()
    {
        await using var host = await CadHost.StartAsync();

        CadHost.Change(host, CadHost.Worker, "/job/suspend/hangTimeMs", "@secret(globex.lairforce.escrowPin)");
        var result = await CadHost.DropAsync(host, "anvil-1t", Guid.NewGuid());

        result.GetProperty("suspended").GetBoolean().ShouldBeTrue();
        result.GetProperty("hangTimeMs").GetInt32().ShouldBe(0);
        result.GetProperty("verdict").GetString().ShouldBe(LedgeSimulation.HeldThenDrifted);
    }

    // A tenant whose documents list no part has an empty catalog, and nothing to drop.
    [Fact]
    public async Task WithoutACatalog_NothingCanBeDropped()
    {
        await using var host = await CadHost.StartAsync();

        host.Stage.PatchConfiguration(CadHost.LooneyCad, CadHost.Remove("/cad/catalogParts")).ShouldBeTrue();
        host.Stage.PatchConfiguration(CadHost.AnvilLogistics, CadHost.Remove("/cad/catalogParts")).ShouldBeTrue();
        host.Advance(ExhibitionAppHost.PastIdle);

        var tenant = await host.TenantAsync(CadHost.AnvilLogistics);
        var answer = await host.PostAsync(CadHost.Simulations, new { part = "anvil-1t" }, Guid.NewGuid());

        tenant.GetProperty("settings").GetProperty("catalogParts").GetRawText().ShouldBe("[]");
        (answer.Status, answer.Code).ShouldBe((HttpStatusCode.BadRequest, "InvalidInput"));
    }

    [Fact]
    public async Task TheState_KeepsTheLastFiveSimulations_OldestFirst()
    {
        await using var host = await CadHost.StartAsync();
        var session = Guid.NewGuid();
        string[] parts = ["anvil-1t", "anvil-10t", "anvil-100t", "grand-piano", "safe", "dehydrated-boulder", "anvil-1t"];
        JsonElement state = default;

        foreach (var part in parts)
        {
            host.Advance(TimeSpan.FromSeconds(1));
            state = (await host.PostAsync(CadHost.Simulations, new { part }, session)).Json.GetProperty("state");
        }

        var simulations = state.GetProperty("simulations").EnumerateArray().ToList();

        simulations.Count.ShouldBe(CadApp.KeptSimulations);
        simulations.Select(simulation => simulation.GetProperty("part").GetString()).ShouldBe(parts[^5..]);
        simulations.ShouldAllBe(simulation => simulation.EnumerateObject().Select(member => member.Name)
            .SequenceEqual(new[] { "part", "kind", "weightKg", "suspended", "hangTimeMs", "falls", "drawing", "verdict" }));
        state.GetProperty("startedAt").GetString().ShouldBe("2026-12-01T10:00:01Z");
        state.EnumerateObject().Select(member => member.Name).ShouldBe(["startedAt", "simulations"]);

        // The tenant shows the same state to the same visitor, and none of it to another.
        (await host.TenantAsync(CadHost.AnvilLogistics, session)).GetProperty("state").GetRawText().ShouldBe(state.GetRawText());
        (await host.TenantAsync(CadHost.AnvilLogistics, Guid.NewGuid())).GetProperty("state").GetRawText().ShouldBe("""{"startedAt":null,"simulations":[]}""");
        Sessions.Count(host).ShouldBe(1);
    }

    // A simulation in the state is what it was when it ran: a later change of the configuration does not rewrite it.
    [Fact]
    public async Task AKeptSimulation_StaysAsItWas_WhenTheConfigurationChanges()
    {
        await using var host = await CadHost.StartAsync();
        var session = Guid.NewGuid();
        await CadHost.DropAsync(host, "anvil-1t", session);

        host.Stage.PatchConfiguration(CadHost.Department, CadHost.Replace("/physics/gravityDelayMs", 8000));
        CadHost.Change(host, CadHost.LooneyCad, "/cad/simulation/gravity", 9.81);
        var answer = await host.PostAsync(CadHost.Simulations, new { part = "anvil-1t" }, session);

        var simulations = answer.Json.GetProperty("state").GetProperty("simulations").EnumerateArray().ToList();

        simulations.Select(simulation => simulation.GetProperty("hangTimeMs").GetInt32()).ShouldBe([3000, 8000]);
        simulations.Select(simulation => simulation.GetProperty("falls").GetBoolean()).ShouldBe([false, true]);
        JsonValues.Has(simulations[0], "fallMs").ShouldBeFalse();
        simulations[1].GetProperty("fallMs").GetInt32().ShouldBe(2019);
    }

    // A part is one of the tenant's own catalog. What was sent is neither kept nor answered.
    [Theory]
    [InlineData("anvil-1000t")]
    [InlineData("Anvil-1t")]
    [InlineData(" anvil-1t")]
    [InlineData("anvil")]
    [InlineData("")]
    [InlineData("the coyote wrote this himself")]
    public async Task APartThatIsNotInTheTenantsCatalog_Is400(string part)
    {
        await using var host = await CadHost.StartAsync();
        var session = Guid.NewGuid();

        var answer = await host.PostAsync(CadHost.Simulations, new { part }, session);

        answer.Status.ShouldBe(HttpStatusCode.BadRequest);
        answer.IsProblem.ShouldBeTrue();
        answer.Code.ShouldBe("InvalidInput");
        answer.Json.GetProperty("detail").GetString().ShouldBe("A simulation takes a part: one of catalogParts of this tenant's settings.");
        answer.Text.ShouldNotContain("coyote");
        Sessions.Count(host).ShouldBe(0);
        (await host.TenantAsync(CadHost.AnvilLogistics, session)).GetProperty("state").GetRawText().ShouldBe("""{"startedAt":null,"simulations":[]}""");
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"part":null}""")]
    [InlineData("""{"part":7}""")]
    [InlineData("""{"parts":["anvil-1t"]}""")]
    [InlineData("anvil-1t")]
    public async Task ABodyWithoutAPart_Is400(string body)
    {
        await using var host = await CadHost.StartAsync();
        var request = new HttpRequestMessage(HttpMethod.Post, CadHost.Simulations) { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") };

        var answer = await host.SendAsync(request, Guid.NewGuid().ToString());

        (answer.Status, answer.Code).ShouldBe((HttpStatusCode.BadRequest, "InvalidInput"));
        Sessions.Count(host).ShouldBe(0);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("coyote")]
    public async Task ASimulationWithoutASession_Is400(string? session)
    {
        await using var host = await CadHost.StartAsync();

        var answer = await host.PostAsync(CadHost.Simulations, new { part = "anvil-1t" }, session);

        (answer.Status, answer.Code).ShouldBe((HttpStatusCode.BadRequest, "InvalidInput"));
    }

    private static async Task<bool[]> SuspendedAsync(ExhibitionAppHost host, Guid session, params string[] parts)
    {
        var suspended = new List<bool>();

        foreach (var part in parts)
        {
            suspended.Add((await CadHost.DropAsync(host, part, session)).GetProperty("suspended").GetBoolean());
        }

        return [.. suspended];
    }
}
