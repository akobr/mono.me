using System.Net;
using System.Text.Json;

using _42.Platform.Exhibition.Apps.Shared.UnitTests.Support;

namespace _42.Platform.Exhibition.Apps.Crm.UnitTests;

// The three tenants of the CRM at the baseline of the stage: what the application makes of their configurations.
public class TenantTests
{
    private const string AutoReply = "We're sorry the product did not work as expected. Have you considered ordering a bigger one?";

    [Fact]
    public async Task TheCrm_SaysWhoItIs()
    {
        await using var host = await CrmHost.StartAsync();

        var root = await host.GetAsync("/");
        var app = await host.GetAsync("/api/app");

        root.Status.ShouldBe(HttpStatusCode.OK);
        (root.Json.GetProperty("app").GetString(), root.Json.GetProperty("solution").GetString()).ShouldBe(("crm", "rst.crm"));
        root.Json.GetProperty("version").GetString().ShouldNotBeNullOrWhiteSpace();

        app.Status.ShouldBe(HttpStatusCode.OK);
        app.Json.GetProperty("app").GetString().ShouldBe("crm");
        app.Json.GetProperty("solution").GetProperty("title").GetString().ShouldBe("CRM");
        app.Json.GetProperty("stage").GetRawText().ShouldBe("""{"organization":"fourth-wall","project":"toons-and-tyrants","view":"stage"}""");
    }

    [Fact]
    public async Task TheTenants_AreTheTwoDesksOfBoomDesk_AndLairForceCrm()
    {
        await using var host = await CrmHost.StartAsync();

        var tenants = await host.TenantsAsync();

        tenants.Select(tenant => tenant.GetProperty("key").GetString()).ShouldBe([CrmHost.RocketSkates, CrmHost.TunnelPainting, CrmHost.TalentAcquisition]);
        tenants.Select(tenant => tenant.GetProperty("title").GetString()).ShouldBe(
            ["BoomDesk for Rocket Skates", "BoomDesk for Tunnel Painting R&D", "LairForce CRM for Talent Acquisition"]);
        tenants.ShouldAllBe(tenant => tenant.GetProperty("status").GetString() == "Active" && tenant.GetProperty("application").GetString() == "crm");
        tenants.ShouldAllBe(tenant => tenant.GetProperty("state").GetRawText() == """{"startedAt":null,"tickets":[]}""");
        tenants.Select(tenant => tenant.GetProperty("company").GetString()).ShouldBe(["acme", "acme", "globex"]);
        tenants.Select(tenant => tenant.GetProperty("department").GetString()).ShouldBe(["rocket-skates", "tunnel-painting", "talent-acquisition"]);
    }

    // The only tenant with a rule for the priority: the top speed of its Department is above 1000 km/h.
    [Fact]
    public async Task RocketSkates_IsBoomDesk_WithCriticalTickets()
    {
        await using var host = await CrmHost.StartAsync();

        var settings = (await host.TenantAsync(CrmHost.RocketSkates)).GetProperty("settings");

        Names(settings).ShouldBe(["application", "branding", "support", "features", "tickets", "customers", "seats"]);
        settings.GetProperty("application").GetRawText().ShouldBe("""{"name":"BoomDesk","version":"3.14.0","url":"https://boomdesk.acme.example/v2"}""");
        settings.GetProperty("branding").GetRawText().ShouldBe("""{"primaryColor":"#E8412C","tagline":"Quality products. Questionable outcomes."}""");
        settings.GetProperty("support").GetRawText().ShouldBe("""{"tier":"platinum","responseMinutes":60}""");
        settings.GetProperty("features").EnumerateArray().Select(feature => feature.GetString()).ShouldBe(
            ["accounts", "contacts", "pipeline", "sso", "cartoon-physics", "instant-delivery", "incident-reports", "soot-detection", "launch-log", "crater-photos"]);
        settings.GetProperty("tickets").GetRawText().ShouldBe(
            $$"""{"prefix":"BOOM","numberFormat":"BOOM-000000","categories":["failed-to-stop","ignition-stuck","reached-orbit"],"queue":"propulsion-incidents","escalateTo":"Rhoda Rocket","priority":"critical","autoCloseAfterMinutes":3,"autoReply":"{{AutoReply}}","digest":"hourly"}""");
        settings.GetProperty("customers").GetRawText().ShouldBe("""{"singleCustomerMode":true,"customerOfRecord":"A. Coyote, Super Genius"}""");
        settings.GetProperty("seats").GetRawText().ShouldBe("23");
    }

    // No rule, so the default priority; and its tickets do not close themselves.
    [Fact]
    public async Task TunnelPainting_IsBoomDesk_WithNormalTickets()
    {
        await using var host = await CrmHost.StartAsync();

        var settings = (await host.TenantAsync(CrmHost.TunnelPainting)).GetProperty("settings");

        Names(settings).ShouldBe(["application", "branding", "support", "features", "tickets", "customers", "seats"]);
        settings.GetProperty("application").GetProperty("name").GetString().ShouldBe("BoomDesk");
        settings.GetProperty("branding").GetProperty("primaryColor").GetString().ShouldBe("#E8412C");
        settings.GetProperty("tickets").GetRawText().ShouldBe(
            $$"""{"prefix":"BOOM","numberFormat":"BOOM-000000","categories":["ran-into-painted-tunnel","train-came-out-of-painting","paint-still-wet"],"queue":"illusion-incidents","escalateTo":"Vincent van Gopher","priority":"normal","autoReply":"{{AutoReply}}","digest":"hourly"}""");
        settings.GetProperty("customers").GetRawText().ShouldBe("""{"singleCustomerMode":true,"customerOfRecord":"A. Coyote, Super Genius"}""");
        settings.GetProperty("seats").GetRawText().ShouldBe("17");
    }

    // Another Application: its tickets are candidates by their stage, it has a ransom and threats, and no customers,
    // queue or automatic reply. Its seats come from a math binding, as 128.0.
    [Fact]
    public async Task TalentAcquisition_IsLairForceCrm()
    {
        await using var host = await CrmHost.StartAsync();

        var settings = (await host.TenantAsync(CrmHost.TalentAcquisition)).GetProperty("settings");

        Names(settings).ShouldBe(["application", "branding", "support", "features", "tickets", "ransom", "threats", "seats"]);
        settings.GetProperty("application").GetRawText().ShouldBe("""{"name":"LairForce CRM","version":"2026.10","url":"https://lairforce.globex.example"}""");
        settings.GetProperty("branding").GetRawText().ShouldBe("""{"primaryColor":"#7A2BD1","tagline":"We're a family. A very well-funded family."}""");
        settings.GetProperty("support").GetRawText().ShouldBe("""{"tier":"diamond","responseMinutes":5}""");
        settings.GetProperty("tickets").GetRawText().ShouldBe(
            """{"prefix":"HIRE","numberFormat":"HIRE-000000","categories":["spotted","charmed","relocated","hammock-assigned"],"priority":"normal","digest":"realtime"}""");
        settings.GetProperty("ransom").GetRawText().ShouldBe("""{"currency":"XAU","defaultAmount":100000000000}""");
        settings.GetProperty("threats").GetRawText().ShouldBe("""{"tectonicDisruption":true}""");
        settings.GetProperty("seats").GetRawText().ShouldBe("128");
    }

    // The escrow PIN of the ransom is a secret, which the reader's machine may not read. It is no setting, and the
    // document shows it as the binding it is stored as.
    [Fact]
    public async Task ASecretOfTheDocument_IsNoSetting()
    {
        await using var host = await CrmHost.StartAsync();

        var tenants = await host.GetAsync("/api/tenants");
        var configuration = await host.GetAsync($"/api/tenants/{CrmHost.TalentAcquisition}/configuration");

        tenants.Text.ShouldNotContain("escrow");
        configuration.Json.GetProperty("content").GetProperty("crm").GetProperty("ransom").GetProperty("escrowPin").GetString().ShouldBe("@secret(globex.lairforce.escrowPin)");
    }

    [Fact]
    public async Task ARead_StartsNoSession()
    {
        await using var host = await CrmHost.StartAsync();

        for (var index = 0; index < 30; index++)
        {
            var session = Guid.NewGuid();
            (await host.TenantsAsync(session)).ShouldAllBe(tenant => tenant.GetProperty("state").GetRawText() == """{"startedAt":null,"tickets":[]}""");
            (await host.GetAsync($"/api/tenants/{CrmHost.RocketSkates}/configuration", session)).Status.ShouldBe(HttpStatusCode.OK);
        }

        Sessions.Count(host).ShouldBe(0);
    }

    [Theory]
    [InlineData("exe.acme.crm.anvil-logistics")]
    [InlineData("exe.acme.hr.rocket-skates")]
    [InlineData("exe.globex.social.doomsday-ux")]
    [InlineData("usg.acme.crm")]
    public async Task AKeyThatIsNoTenantOfTheCrm_Is404_WithoutACallOfThePlatform(string key)
    {
        await using var host = await CrmHost.StartAsync();
        await host.TenantsAsync();
        host.Platform.ClearCalls();
        host.Advance(ExhibitionAppHost.PastIdle);

        var read = await host.GetAsync($"/api/tenants/{key}/configuration");
        var ticket = await host.PostAsync(CrmHost.Tickets(key), new { category = "failed-to-stop" }, Guid.NewGuid());

        (read.Status, read.Code).ShouldBe((HttpStatusCode.NotFound, "TenantNotFound"));
        (ticket.Status, ticket.Code).ShouldBe((HttpStatusCode.NotFound, "TenantNotFound"));
        host.Platform.Calls.ShouldBeEmpty();
    }

    private static string[] Names(JsonElement json)
    {
        return [.. json.EnumerateObject().Select(member => member.Name)];
    }
}
