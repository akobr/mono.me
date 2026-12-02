using System.Net;
using System.Text.Json;

using _42.Platform.Exhibition.Apps.Shared.UnitTests.Support;

namespace _42.Platform.Exhibition.Apps.Hr.UnitTests;

// The four tenants of HR at the baseline of the stage: what the application makes of their configurations.
public class TenantTests
{
    private const string ToonDayHr = """{"name":"ToonDayHR","version":"2.0.0-flattened","url":"https://toonday.acme.example"}""";
    private const string Acme = """{"primaryColor":"#E8412C","tagline":"Quality products. Questionable outcomes."}""";
    private const string Gold = """{"tier":"gold","responseMinutes":120}""";
    private const string Payroll = """{"cycle":"monthly","payday":25,"currency":"USD"}""";
    private const string Onboarding = """{"checklist":["contract","badge","laptop"],"durationDays":14}""";
    private const string Methods = """["accordion-shake","inflate-with-bicycle-pump","peel-off-the-pavement"]""";

    private static readonly string[] ToonDayHrSettings =
        ["application", "branding", "support", "features", "leave", "payroll", "reviews", "onboarding", "survival", "reconstitution", "riskProfile", "seats"];

    [Fact]
    public async Task Hr_SaysWhoItIs()
    {
        await using var host = await HrHost.StartAsync();

        var root = await host.GetAsync("/");
        var app = await host.GetAsync("/api/app");

        root.Status.ShouldBe(HttpStatusCode.OK);
        (root.Json.GetProperty("app").GetString(), root.Json.GetProperty("solution").GetString()).ShouldBe(("hr", "rst.hr"));
        root.Json.GetProperty("version").GetString().ShouldNotBeNullOrWhiteSpace();

        app.Status.ShouldBe(HttpStatusCode.OK);
        app.Json.GetProperty("app").GetString().ShouldBe("hr");
        app.Json.GetProperty("solution").GetProperty("key").GetString().ShouldBe("rst.hr");
        app.Json.GetProperty("solution").GetProperty("title").GetString().ShouldBe("HR");
        app.Json.GetProperty("solution").GetProperty("values").GetProperty("productOwner").GetString().ShouldBe("Iris Onboard");
        app.Json.GetProperty("stage").GetRawText().ShouldBe("""{"organization":"fourth-wall","project":"toons-and-tyrants","view":"stage"}""");
    }

    [Fact]
    public async Task TheTenants_AreThreeDepartmentsOfToonDayHr_AndHammockHr()
    {
        await using var host = await HrHost.StartAsync();

        var tenants = await host.TenantsAsync();

        tenants.Select(tenant => tenant.GetProperty("key").GetString()).ShouldBe(
            [HrHost.AnvilLogistics, HrHost.RocketSkates, HrHost.TunnelPainting, HrHost.TalentAcquisition]);
        tenants.Select(tenant => tenant.GetProperty("title").GetString()).ShouldBe(
            ["ToonDayHR for Anvil Logistics", "ToonDayHR for Rocket Skates", "ToonDayHR for Tunnel Painting R&D", "HammockHR for Talent Acquisition"]);
        tenants.ShouldAllBe(tenant => tenant.GetProperty("status").GetString() == "Active" && tenant.GetProperty("application").GetString() == "hr");
        tenants.Select(tenant => tenant.GetProperty("company").GetString()).ShouldBe(["acme", "acme", "acme", "globex"]);
        tenants.Select(tenant => tenant.GetProperty("department").GetString()).ShouldBe(["anvil-logistics", "rocket-skates", "tunnel-painting", "talent-acquisition"]);
        tenants.Select(tenant => tenant.GetProperty("settings").GetProperty("application").GetProperty("name").GetString()).ShouldBe(
            ["ToonDayHR", "ToonDayHR", "ToonDayHR", "HammockHR"]);
        tenants[0].GetProperty("labels").EnumerateArray().Select(label => label.GetString()).ShouldBe(["production", "high-risk", "schema-validated"]);
        tenants[3].GetProperty("labels").EnumerateArray().Select(label => label.GetString()).ShouldBe(["production", "relocation"]);
    }

    // Each tenant has its own four employees, with nothing lost and nothing taken before the visitor's first action.
    [Fact]
    public async Task EveryTenant_HasItsOwnRosterOfFour()
    {
        await using var host = await HrHost.StartAsync();

        var tenants = await host.TenantsAsync(Guid.NewGuid());

        tenants.Select(tenant => tenant.GetProperty("state").GetRawText()).ShouldBe(
            [HrHost.AnvilLogisticsRoster, HrHost.RocketSkatesRoster, HrHost.TunnelPaintingRoster, HrHost.TalentAcquisitionRoster]);

        var ids = tenants.SelectMany(tenant => tenant.GetProperty("state").GetProperty("employees").EnumerateArray()).Select(employee => employee.GetProperty("id").GetString()).ToList();
        ids.Count.ShouldBe(16);
        ids.ShouldBeUnique();
    }

    // Seven bonus days on the AppUsage, an alert after three losses, and seats that a math binding counts as 43.0.
    [Fact]
    public async Task AnvilLogistics_IsToonDayHr_WithNineLives()
    {
        await using var host = await HrHost.StartAsync();

        var settings = (await host.TenantAsync(HrHost.AnvilLogistics)).GetProperty("settings");

        Names(settings).ShouldBe(ToonDayHrSettings);
        settings.GetProperty("application").GetRawText().ShouldBe(ToonDayHr);
        settings.GetProperty("branding").GetRawText().ShouldBe(Acme);
        settings.GetProperty("support").GetRawText().ShouldBe(Gold);
        settings.GetProperty("features").EnumerateArray().Select(feature => feature.GetString()).ShouldBe(
            ["employee-records", "payroll", "leave", "sso", "cartoon-physics", "instant-delivery", "survival-tracking", "reconstitution", "anvil-tracking", "look-down-detection", "hard-hat-inspections"]);
        settings.GetProperty("leave").GetRawText().ShouldBe("""{"baseDays":20,"bonusDays":7,"totalDays":27,"carryOver":true}""");
        settings.GetProperty("payroll").GetRawText().ShouldBe(Payroll);
        settings.GetProperty("reviews").GetRawText().ShouldBe("""{"frequency":"after-every-incident"}""");
        settings.GetProperty("onboarding").GetRawText().ShouldBe(Onboarding);
        settings.GetProperty("survival").GetRawText().ShouldBe(
            """{"enabled":true,"livesPerEmployee":9,"resetCycle":"per-episode","alertAfterLosses":3,"alertChannel":"#anvils-overhead"}""");
        settings.GetProperty("reconstitution").GetRawText().ShouldBe($$"""{"methods":{{Methods}},"maxPerDay":3,"requiresForm":"TD-7 (Flattened)"}""");
        settings.GetProperty("riskProfile").GetRawText().ShouldBe("\"high\"");
        settings.GetProperty("seats").GetRawText().ShouldBe("43");
    }

    [Fact]
    public async Task RocketSkates_IsToonDayHr_WithAnEarlyAlert_AndFiveReconstitutionsADay()
    {
        await using var host = await HrHost.StartAsync();

        var settings = (await host.TenantAsync(HrHost.RocketSkates)).GetProperty("settings");

        Names(settings).ShouldBe(ToonDayHrSettings);
        settings.GetProperty("application").GetRawText().ShouldBe(ToonDayHr);
        settings.GetProperty("branding").GetRawText().ShouldBe(Acme);
        settings.GetProperty("leave").GetRawText().ShouldBe("""{"baseDays":20,"bonusDays":10,"totalDays":30,"carryOver":true}""");
        settings.GetProperty("payroll").GetRawText().ShouldBe(Payroll);
        settings.GetProperty("reviews").GetRawText().ShouldBe("""{"frequency":"after-every-incident"}""");
        settings.GetProperty("onboarding").GetRawText().ShouldBe(Onboarding);
        settings.GetProperty("survival").GetRawText().ShouldBe(
            """{"enabled":true,"livesPerEmployee":9,"resetCycle":"per-episode","alertAfterLosses":2,"alertChannel":"#skates-launch-log"}""");
        settings.GetProperty("reconstitution").GetRawText().ShouldBe($$"""{"methods":{{Methods}},"maxPerDay":5,"requiresForm":"TD-7 (Flattened)"}""");
        settings.GetProperty("riskProfile").GetRawText().ShouldBe("\"extreme\"");
        settings.GetProperty("seats").GetRawText().ShouldBe("26");
    }

    // It sets no limit of its own, so it has the three reconstitutions a day of the Application.
    [Fact]
    public async Task TunnelPainting_IsToonDayHr_WithALateAlert()
    {
        await using var host = await HrHost.StartAsync();

        var settings = (await host.TenantAsync(HrHost.TunnelPainting)).GetProperty("settings");

        Names(settings).ShouldBe(ToonDayHrSettings);
        settings.GetProperty("leave").GetRawText().ShouldBe("""{"baseDays":20,"bonusDays":2,"totalDays":22,"carryOver":true}""");
        settings.GetProperty("survival").GetRawText().ShouldBe(
            """{"enabled":true,"livesPerEmployee":9,"resetCycle":"per-episode","alertAfterLosses":5,"alertChannel":"#trompe-loeil"}""");
        settings.GetProperty("reconstitution").GetRawText().ShouldBe($$"""{"methods":{{Methods}},"maxPerDay":3,"requiresForm":"TD-7 (Flattened)"}""");
        settings.GetProperty("riskProfile").GetRawText().ShouldBe("\"medium\"");
        settings.GetProperty("seats").GetRawText().ShouldBe("17");
    }

    // Another Application: it relocates and has a dress code, pays bonuses in gold bars, onboards in half a day, and
    // counts no lives. What only ToonDayHR has is absent, not null.
    [Fact]
    public async Task TalentAcquisition_IsHammockHr_WithoutSurvival()
    {
        await using var host = await HrHost.StartAsync();

        var settings = (await host.TenantAsync(HrHost.TalentAcquisition)).GetProperty("settings");

        Names(settings).ShouldBe(["application", "branding", "support", "features", "leave", "payroll", "reviews", "onboarding", "relocation", "dressCode", "seats"]);
        settings.GetProperty("application").GetRawText().ShouldBe("""{"name":"HammockHR","version":"4.2.0","url":"https://lair.globex.example/hammock"}""");
        settings.GetProperty("branding").GetRawText().ShouldBe("""{"primaryColor":"#7A2BD1","tagline":"We're a family. A very well-funded family."}""");
        settings.GetProperty("support").GetRawText().ShouldBe(Gold);
        settings.GetProperty("features").EnumerateArray().Select(feature => feature.GetString()).ShouldBe(
            ["employee-records", "payroll", "leave", "sso", "hammock-mode", "world-domination", "relocation", "perks-marketplace", "candidate-radar", "express-relocation"]);
        settings.GetProperty("leave").GetRawText().ShouldBe("""{"baseDays":20,"bonusDays":15,"totalDays":35,"carryOver":true}""");
        settings.GetProperty("payroll").GetRawText().ShouldBe("""{"cycle":"monthly","payday":25,"currency":"XAU","bonusDelivery":"gold bars, hand-delivered by the CEO"}""");
        settings.GetProperty("reviews").GetRawText().ShouldBe("""{"frequency":"annual"}""");
        settings.GetProperty("onboarding").GetRawText().ShouldBe(
            """{"checklist":["contract","badge","laptop","hammock-fitting","monorail-pass","lair-orientation","meet-hank"],"durationDays":0.5}""");
        settings.GetProperty("relocation").GetRawText().ShouldBe(
            """{"package":"Cypress Creek Deluxe","includes":["split-level home","moving truck","welcome basket"],"quarterlyTarget":128}""");
        settings.GetProperty("dressCode").GetRawText().ShouldBe("""{"default":"casual","neckties":"strongly discouraged","shoes":"optional"}""");
        settings.GetProperty("seats").GetRawText().ShouldBe("64");

        settings.GetRawText().ShouldNotContain("survival");
        settings.GetRawText().ShouldNotContain("riskProfile");
        settings.GetRawText().ShouldNotContain("null");
    }

    // The total is a math binding of base plus bonus, which the platform answers as a decimal. A setting is the whole
    // number, so the SPA and the catalog compare 27 with 27.
    [Theory]
    [InlineData(HrHost.AnvilLogistics, 27)]
    [InlineData(HrHost.RocketSkates, 30)]
    [InlineData(HrHost.TunnelPainting, 22)]
    [InlineData(HrHost.TalentAcquisition, 35)]
    public async Task TheTotalOfLeave_IsAWholeNumber_ThoughTheDocumentHasADecimal(string key, int total)
    {
        await using var host = await HrHost.StartAsync();

        var tenant = await host.TenantAsync(key);
        var configuration = await host.GetAsync($"/api/tenants/{key}/configuration");

        configuration.Status.ShouldBe(HttpStatusCode.OK);
        configuration.Json.GetProperty("content").GetProperty("hr").GetProperty("leave").GetProperty("totalDays").GetRawText().ShouldBe($"{total}.0");
        tenant.GetProperty("settings").GetProperty("leave").GetProperty("totalDays").GetRawText().ShouldBe($"{total}");
    }

    [Fact]
    public async Task ARead_StartsNoSession()
    {
        await using var host = await HrHost.StartAsync();

        for (var index = 0; index < 30; index++)
        {
            var session = Guid.NewGuid();
            (await host.TenantAsync(HrHost.RocketSkates, session)).GetProperty("state").GetRawText().ShouldBe(HrHost.RocketSkatesRoster);
            (await host.GetAsync($"/api/tenants/{HrHost.RocketSkates}/configuration", session)).Status.ShouldBe(HttpStatusCode.OK);
        }

        Sessions.Count(host).ShouldBe(0);
    }

    [Theory]
    [InlineData("exe.acme.hr.doomsday-ux")]
    [InlineData("exe.acme.crm.rocket-skates")]
    [InlineData("exe.globex.social.talent-acquisition")]
    [InlineData("usg.acme.hr")]
    [InlineData("rst.hr")]
    public async Task AKeyThatIsNoTenantOfHr_Is404_WithoutACallOfThePlatform(string key)
    {
        await using var host = await HrHost.StartAsync();
        await host.TenantsAsync();
        host.Platform.ClearCalls();
        host.Advance(ExhibitionAppHost.PastIdle);

        var read = await host.GetAsync($"/api/tenants/{key}/configuration");
        var incident = await host.PostAsync(HrHost.Incidents(key), new { employee = "axel-rate" }, Guid.NewGuid());
        var leave = await host.PostAsync(HrHost.LeaveRequests(key), new { employee = "axel-rate", days = 2 }, Guid.NewGuid());

        (read.Status, read.Code).ShouldBe((HttpStatusCode.NotFound, "TenantNotFound"));
        (incident.Status, incident.Code).ShouldBe((HttpStatusCode.NotFound, "TenantNotFound"));
        (leave.Status, leave.Code).ShouldBe((HttpStatusCode.NotFound, "TenantNotFound"));
        host.Platform.Calls.ShouldBeEmpty();
    }

    private static string[] Names(JsonElement json)
    {
        return [.. json.EnumerateObject().Select(member => member.Name)];
    }
}
