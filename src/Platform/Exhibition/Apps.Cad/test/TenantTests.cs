using System.Net;
using System.Text.Json;

using _42.Platform.Exhibition.Apps.Shared.UnitTests.Support;

namespace _42.Platform.Exhibition.Apps.Cad.UnitTests;

// The one tenant of LooneyCAD at the baseline of the stage: what the application makes of its configuration, and of
// the JobInstance of its worker.
public class TenantTests
{
    private const string NoSimulations = """{"startedAt":null,"simulations":[]}""";

    [Fact]
    public async Task LooneyCad_SaysWhoItIs()
    {
        await using var host = await CadHost.StartAsync();

        var root = await host.GetAsync("/");
        var app = await host.GetAsync("/api/app");

        root.Status.ShouldBe(HttpStatusCode.OK);
        (root.Json.GetProperty("app").GetString(), root.Json.GetProperty("solution").GetString()).ShouldBe(("cad", "rst.cad"));
        root.Json.GetProperty("version").GetString().ShouldNotBeNullOrWhiteSpace();

        app.Status.ShouldBe(HttpStatusCode.OK);
        app.Json.GetProperty("app").GetString().ShouldBe("cad");
        app.Json.GetProperty("solution").GetProperty("key").GetString().ShouldBe("rst.cad");
        app.Json.GetProperty("solution").GetProperty("title").GetString().ShouldBe("CAD");
        app.Json.GetProperty("stage").GetRawText().ShouldBe("""{"organization":"fourth-wall","project":"toons-and-tyrants","view":"stage"}""");
    }

    // CAD has one AppUsage. The JobInstance below it is a document that the application reads, and no tenant.
    [Fact]
    public async Task TheOnlyTenant_IsLooneyCadForAnvilLogistics()
    {
        await using var host = await CadHost.StartAsync();

        var tenant = (await host.TenantsAsync()).ShouldHaveSingleItem();

        Names(tenant).ShouldBe(["key", "company", "application", "department", "title", "status", "labels", "read", "settings", "state"]);
        tenant.GetProperty("key").GetString().ShouldBe(CadHost.AnvilLogistics);
        tenant.GetProperty("company").GetString().ShouldBe("acme");
        tenant.GetProperty("application").GetString().ShouldBe("cad");
        tenant.GetProperty("department").GetString().ShouldBe("anvil-logistics");
        tenant.GetProperty("title").GetString().ShouldBe("LooneyCAD for Anvil Logistics");
        tenant.GetProperty("status").GetString().ShouldBe("Active");
        tenant.GetProperty("labels").GetRawText().ShouldBe("""["production","physics-optional"]""");
        tenant.GetProperty("read").GetProperty("version").GetInt32().ShouldBe(1);
        tenant.GetProperty("read").GetProperty("readAt").GetString().ShouldBe("2026-12-01T10:00:00Z");
        tenant.GetProperty("read").GetProperty("stale").GetBoolean().ShouldBeFalse();
        tenant.GetProperty("read").GetProperty("error").ValueKind.ShouldBe(JsonValueKind.Null);
        tenant.GetProperty("state").GetRawText().ShouldBe(NoSimulations);
    }

    // Every row of the settings table, with the values of the data set: the Solution's CAD as the Application, the
    // Department and the AppUsage changed it.
    [Fact]
    public async Task TheSettings_AreWhatTheConfigurationOfTheTenantSays()
    {
        await using var host = await CadHost.StartAsync();

        var settings = (await host.TenantAsync(CadHost.AnvilLogistics)).GetProperty("settings");

        Names(settings).ShouldBe(
        [
            "application", "branding", "support", "features",
            "units", "precisionMm", "simulation", "rendering", "exportFormats", "catalogParts", "projects", "collaboration",
            "physics", "inventory", "safety", "job",
        ]);

        settings.GetProperty("application").GetRawText().ShouldBe("""{"name":"LooneyCAD","version":"11.2","licenseServer":"licenses.acme.example:27000"}""");
        settings.GetProperty("branding").GetRawText().ShouldBe("""{"primaryColor":"#E8412C","tagline":"Quality products. Questionable outcomes."}""");
        settings.GetProperty("support").GetRawText().ShouldBe("""{"tier":"platinum","responseMinutes":30}""");
        settings.GetProperty("features").EnumerateArray().Select(feature => feature.GetString()).ShouldBe(
        [
            "3d-modeling", "assemblies", "simulation", "sso", "cartoon-physics", "instant-delivery", "portable-holes", "speed-lines",
            "anvil-tracking", "look-down-detection", "ledge-detection",
        ]);

        settings.GetProperty("units").GetRawText().ShouldBe("\"imperial-ish\"");
        settings.GetProperty("precisionMm").GetRawText().ShouldBe("0.01");
        settings.GetProperty("simulation").GetRawText().ShouldBe(
            """{"gravity":0,"friction":false,"structuralIntegrity":"suggested","looseObjectScan":true,"ledgeDetectionCm":5}""");
        settings.GetProperty("rendering").GetRawText().ShouldBe(
            """{"engine":"raytracer","maxSamples":1024,"outlines":true,"style":"cel-shaded","speedLines":true}""");
        settings.GetProperty("exportFormats").GetRawText().ShouldBe("""["step","stl","dwg","acme-blueprint"]""");
        settings.GetProperty("catalogParts").GetRawText().ShouldBe("""["anvil-1t","anvil-10t","grand-piano","safe","dehydrated-boulder","anvil-100t"]""");
        settings.GetProperty("projects").GetRawText().ShouldBe("""["Overhead Anvil Rig Mk. IV","Piano on a Rope (Concert Edition)"]""");
        settings.GetProperty("collaboration").GetRawText().ShouldBe("""{"maxEditors":10}""");
        settings.GetProperty("physics").GetRawText().ShouldBe("""{"gravity":"optional","gravityDelayMs":3000}""");
        settings.GetProperty("inventory").GetRawText().ShouldBe("""{"anvilStockTons":980,"reorderAtTons":100}""");
        settings.GetProperty("safety").GetRawText().ShouldBe("""{"hazardLevel":"extreme","mandatoryGear":["helmet","umbrella","parachute","tiny 'help' sign"]}""");
    }

    // The job is no member of the tenant's own document: it is the job of the JobInstance, read as a second document.
    // That document has a physics of its own ("suspended-until-looked-down"), which is not the tenant's.
    [Fact]
    public async Task TheJob_IsTheJobInstanceOfTheWorker_ReadAsASecondDocument()
    {
        await using var host = await CadHost.StartAsync();

        var settings = (await host.TenantAsync(CadHost.AnvilLogistics)).GetProperty("settings");
        var configuration = await host.GetAsync($"/api/tenants/{CadHost.AnvilLogistics}/configuration");

        settings.GetProperty("job").GetRawText().ShouldBe(
            """{"scan":{"objects":["anvil","piano","safe","boulder"],"minWeightKg":100,"intervalSeconds":2},"suspend":{"until":"user_looked_down","hangTimeMs":3000},"onTimeout":"let-go"}""");
        settings.GetProperty("physics").GetProperty("gravity").GetString().ShouldBe("optional");

        host.Platform.Count(FakeStoryteller.ResolvedRoute, CadHost.AnvilLogistics).ShouldBe(1);
        host.Platform.Count(FakeStoryteller.ResolvedRoute, CadHost.Worker).ShouldBe(1);
        host.Platform.Count(FakeStoryteller.ResolvedRoute).ShouldBe(2);

        // The configuration as read is the tenant's document, which has no job.
        configuration.Status.ShouldBe(HttpStatusCode.OK);
        configuration.Json.GetProperty("key").GetString().ShouldBe(CadHost.AnvilLogistics);
        JsonValues.Has(configuration.Json.GetProperty("content"), "job").ShouldBeFalse();
        configuration.Json.GetProperty("content").GetProperty("cad").GetProperty("simulation").GetProperty("gravity").GetRawText().ShouldBe("0");
    }

    // The scenarios compare numbers, and the SPA shows them: a gravity of zero is 0, and 9.81 is 9.81.
    [Fact]
    public async Task TheGravity_IsWrittenAsTheNumberItIs()
    {
        await using var host = await CadHost.StartAsync();

        (await GravityAsync(host)).ShouldBe("0");

        CadHost.Change(host, CadHost.LooneyCad, "/cad/simulation/gravity", 9.81);
        (await GravityAsync(host)).ShouldBe("9.81");

        CadHost.Change(host, CadHost.LooneyCad, "/cad/simulation/gravity", 1.62);
        (await GravityAsync(host)).ShouldBe("1.62");

        CadHost.Change(host, CadHost.LooneyCad, "/cad/simulation/gravity", 10);
        (await GravityAsync(host)).ShouldBe("10");

        CadHost.Change(host, CadHost.LooneyCad, "/cad/simulation/gravity", 0);
        (await GravityAsync(host)).ShouldBe("0");
    }

    // A setting that the documents do not have is absent, never null: the stock of the Department, the projects of
    // the AppUsage, and the style of the Application's rendering.
    [Fact]
    public async Task WhatTheDocumentsDoNotHave_IsAbsent()
    {
        await using var host = await CadHost.StartAsync();

        host.Stage.PatchConfiguration(CadHost.Department, CadHost.Remove("/inventory")).ShouldBeTrue();
        host.Stage.PatchConfiguration(CadHost.AnvilLogistics, CadHost.Remove("/cad/projects")).ShouldBeTrue();
        host.Stage.PatchConfiguration(CadHost.LooneyCad, CadHost.Remove("/cad/rendering/style")).ShouldBeTrue();
        host.Advance(ExhibitionAppHost.PastIdle);

        var answer = await host.GetAsync("/api/tenants");
        var settings = answer.Json.GetProperty("tenants")[0].GetProperty("settings");

        Names(settings).ShouldBe(
        [
            "application", "branding", "support", "features",
            "units", "precisionMm", "simulation", "rendering", "exportFormats", "catalogParts", "collaboration",
            "physics", "safety", "job",
        ]);
        settings.GetProperty("rendering").GetRawText().ShouldBe("""{"engine":"raytracer","maxSamples":1024,"outlines":true,"speedLines":true}""");
        settings.GetRawText().ShouldNotContain("null");
    }

    // A value that the platform left as a binding (a secret that the reader may not read) is no value: the hang time
    // of the worker is absent then, and the rest of the job stays.
    [Fact]
    public async Task ABindingThatStayedAsText_IsNoSetting()
    {
        await using var host = await CadHost.StartAsync();

        CadHost.Change(host, CadHost.Worker, "/job/suspend/hangTimeMs", "@secret(globex.lairforce.escrowPin)");
        var settings = (await host.TenantAsync(CadHost.AnvilLogistics)).GetProperty("settings");

        settings.GetProperty("job").GetRawText().ShouldBe(
            """{"scan":{"objects":["anvil","piano","safe","boulder"],"minWeightKg":100,"intervalSeconds":2},"suspend":{"until":"user_looked_down"},"onTimeout":"let-go"}""");
        settings.GetRawText().ShouldNotContain("@secret");
    }

    [Fact]
    public async Task ARead_StartsNoSession()
    {
        await using var host = await CadHost.StartAsync();

        for (var index = 0; index < 30; index++)
        {
            var session = Guid.NewGuid();
            (await host.TenantsAsync(session)).ShouldAllBe(tenant => tenant.GetProperty("state").GetRawText() == NoSimulations);
            (await host.GetAsync($"/api/tenants/{CadHost.AnvilLogistics}/configuration", session)).Status.ShouldBe(HttpStatusCode.OK);
        }

        Sessions.Count(host).ShouldBe(0);
    }

    // The JobInstance is read for the tenant, but nobody can ask for it: only an AppUsage of CAD is a tenant.
    [Theory]
    [InlineData(CadHost.Worker)]
    [InlineData("exe.acme.cad.rocket-skates")]
    [InlineData("exe.acme.crm.rocket-skates")]
    [InlineData("exe.acme.hr.anvil-logistics")]
    [InlineData("usg.acme.cad")]
    [InlineData("rst.cad")]
    public async Task AKeyThatIsNoTenantOfLooneyCad_Is404_WithoutACallOfThePlatform(string key)
    {
        await using var host = await CadHost.StartAsync();
        await host.TenantsAsync();
        host.Platform.ClearCalls();
        host.Advance(ExhibitionAppHost.PastIdle);

        var read = await host.GetAsync($"/api/tenants/{key}/configuration");
        var simulation = await host.PostAsync(CadHost.SimulationsOf(key), new { part = "anvil-1t" }, Guid.NewGuid());

        (read.Status, read.Code).ShouldBe((HttpStatusCode.NotFound, "TenantNotFound"));
        (simulation.Status, simulation.Code).ShouldBe((HttpStatusCode.NotFound, "TenantNotFound"));
        host.Platform.Calls.ShouldBeEmpty();
    }

    private static async Task<string> GravityAsync(ExhibitionAppHost host)
    {
        var tenant = await host.TenantAsync(CadHost.AnvilLogistics);

        return tenant.GetProperty("settings").GetProperty("simulation").GetProperty("gravity").GetRawText();
    }

    private static string[] Names(JsonElement json)
    {
        return [.. json.EnumerateObject().Select(member => member.Name)];
    }
}
