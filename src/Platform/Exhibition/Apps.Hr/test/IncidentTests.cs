using System.Net;
using System.Text.Json;

using _42.Platform.Exhibition.Apps.Shared.UnitTests.Support;

namespace _42.Platform.Exhibition.Apps.Hr.UnitTests;

// POST /api/tenants/{key}/incidents: an employee of the roster loses a life and is put back together. The lives, the
// alert, the method and the limit of a day are the tenant's configuration; the state counts what happened.
public class IncidentTests
{
    private const string Lives = "/hr/survivalTracking/livesPerEmployee";
    private const string Enabled = "/hr/survivalTracking/enabled";
    private const string MaxPerDay = "/hr/reconstitution/maxPerDay";

    // The first incident of a visitor in Anvil Logistics: eight of nine lives left, no alert yet, the first method.
    [Fact]
    public async Task TheFirstIncident_CostsALife_AndTheEmployeeIsShakenBackIntoShape()
    {
        await using var host = await HrHost.StartAsync();

        var answer = await host.PostAsync(HrHost.Incidents(HrHost.AnvilLogistics), new { employee = "ann-vill" }, Guid.NewGuid());

        answer.Status.ShouldBe(HttpStatusCode.OK);
        answer.Text.ShouldBe(
            """{"outcome":"Done","result":{"employee":"ann-vill","name":"Ann Vill","livesLost":1,"livesLeft":8,"alert":false,"method":"accordion-shake","form":"TD-7 (Flattened)","message":"Shaken back into shape. May play a faint tune when walking."},"state":{"startedAt":"2026-12-01T10:00:00Z","employees":[{"id":"ann-vill","name":"Ann Vill","role":"Senior Anvil Rigger","livesLost":1,"leaveDaysTaken":0},{"id":"luke-downe","name":"Luke Downe","role":"Ledge Inspector","livesLost":0,"leaveDaysTaken":0},{"id":"miles-below","name":"Miles Below","role":"Canyon Floor Surveyor","livesLost":0,"leaveDaysTaken":0},{"id":"hugo-first","name":"Hugo First","role":"Drop Zone Volunteer","livesLost":0,"leaveDaysTaken":0}],"reconstitutionsToday":1},"now":"2026-12-01T10:00:00Z"}""");
    }

    // Rocket Skates raises the alarm after two losses, in the channel of its Department; every loss after that too.
    [Fact]
    public async Task TheAlert_GoesToTheDepartmentsChannel_OnceTheLossesReachTheTenantsNumber()
    {
        await using var host = await HrHost.StartAsync();
        var session = Guid.NewGuid();

        var first = await IncidentAsync(host, HrHost.RocketSkates, "axel-rate", session);
        var second = await IncidentAsync(host, HrHost.RocketSkates, "axel-rate", session);
        var third = await IncidentAsync(host, HrHost.RocketSkates, "axel-rate", session);
        var other = await IncidentAsync(host, HrHost.RocketSkates, "otto-brakes", session);

        (first.GetProperty("livesLost").GetInt32(), first.GetProperty("livesLeft").GetInt32(), first.GetProperty("alert").GetBoolean()).ShouldBe((1, 8, false));
        first.TryGetProperty("alertChannel", out _).ShouldBeFalse();
        (second.GetProperty("livesLost").GetInt32(), second.GetProperty("livesLeft").GetInt32(), second.GetProperty("alert").GetBoolean()).ShouldBe((2, 7, true));
        second.GetProperty("alertChannel").GetString().ShouldBe("#skates-launch-log");
        (third.GetProperty("livesLost").GetInt32(), third.GetProperty("livesLeft").GetInt32(), third.GetProperty("alert").GetBoolean()).ShouldBe((3, 6, true));
        third.GetProperty("alertChannel").GetString().ShouldBe("#skates-launch-log");

        // The losses are an employee's own.
        (other.GetProperty("livesLost").GetInt32(), other.GetProperty("alert").GetBoolean()).ShouldBe((1, false));
    }

    // The channel and the number of losses come from the AppUsage: each Department has its own.
    [Theory]
    [InlineData(HrHost.AnvilLogistics, "luke-downe", 3, "#anvils-overhead")]
    [InlineData(HrHost.RocketSkates, "cliff-hanger", 2, "#skates-launch-log")]
    public async Task EachDepartment_HasItsOwnAlert(string tenant, string employee, int alertAfterLosses, string channel)
    {
        await using var host = await HrHost.StartAsync();
        var session = Guid.NewGuid();
        JsonElement result = default;

        for (var loss = 1; loss <= alertAfterLosses; loss++)
        {
            result = await IncidentAsync(host, tenant, employee, session);
            result.GetProperty("alert").GetBoolean().ShouldBe(loss == alertAfterLosses);
        }

        result.GetProperty("alertChannel").GetString().ShouldBe(channel);
    }

    // The methods of the tenant's list take turns by the count of the session's reconstitutions: no dice.
    [Fact]
    public async Task TheMethod_IsPickedByTheCount_AndEachHasItsOwnMessage()
    {
        await using var host = await HrHost.StartAsync();
        var session = Guid.NewGuid();
        var results = new List<JsonElement>();

        foreach (var employee in new[] { "axel-rate", "otto-brakes", "crash-landon", "cliff-hanger", "axel-rate" })
        {
            results.Add(await IncidentAsync(host, HrHost.RocketSkates, employee, session));
        }

        results.Select(result => result.GetProperty("method").GetString()).ShouldBe(
            ["accordion-shake", "inflate-with-bicycle-pump", "peel-off-the-pavement", "accordion-shake", "inflate-with-bicycle-pump"]);
        results.Select(result => result.GetProperty("message").GetString()).ShouldBe(
        [
            "Shaken back into shape. May play a faint tune when walking.",
            "Inflated back to regulation size. Please keep away from cacti.",
            "Peeled off the pavement and popped back into three dimensions.",
            "Shaken back into shape. May play a faint tune when walking.",
            "Inflated back to regulation size. Please keep away from cacti.",
        ]);
        results.ShouldAllBe(result => result.GetProperty("form").GetString() == "TD-7 (Flattened)");

        // The same clicks of another visitor give the same answers.
        (await IncidentAsync(host, HrHost.RocketSkates, "axel-rate", Guid.NewGuid())).GetProperty("method").GetString().ShouldBe("accordion-shake");
    }

    // The scenario "nine-lives": the Application cuts the lives to three, and every Department of ToonDayHR inherits
    // the cut. The settings show three hearts, an incident counts down from three, and the fourth is refused.
    [Fact]
    public async Task TheLives_FollowTheApplication_InTheSettingsAndInTheIncidents()
    {
        await using var host = await HrHost.StartAsync();
        var session = Guid.NewGuid();
        (await IncidentAsync(host, HrHost.RocketSkates, "axel-rate", session)).GetProperty("livesLeft").GetInt32().ShouldBe(8);

        HrHost.Configure(host, HrHost.ToonDayHr, Lives, 3);

        var tenants = await host.TenantsAsync(session);
        tenants.Take(3).ShouldAllBe(tenant => tenant.GetProperty("settings").GetProperty("survival").GetProperty("livesPerEmployee").GetInt32() == 3);
        JsonValues.Has(tenants[3].GetProperty("settings"), "survival").ShouldBeFalse();

        // What the visitor did stays: one life is lost already, so two of three are left.
        tenants[1].GetProperty("state").GetProperty("employees")[0].GetProperty("livesLost").GetInt32().ShouldBe(1);

        (await IncidentAsync(host, HrHost.RocketSkates, "axel-rate", session)).GetProperty("livesLeft").GetInt32().ShouldBe(1);
        var last = await IncidentAsync(host, HrHost.RocketSkates, "axel-rate", session);
        (last.GetProperty("livesLost").GetInt32(), last.GetProperty("livesLeft").GetInt32()).ShouldBe((3, 0));

        var refused = await host.PostAsync(HrHost.Incidents(HrHost.RocketSkates), new { employee = "axel-rate" }, session);
        refused.Status.ShouldBe(HttpStatusCode.OK);
        refused.Json.GetProperty("outcome").GetString().ShouldBe("Refused");
        refused.Json.GetProperty("reason").GetString().ShouldBe("This employee is out of lives. Please stop dropping things on them.");
        refused.Json.TryGetProperty("result", out _).ShouldBeFalse();
        refused.Json.GetProperty("state").GetProperty("employees")[0].GetProperty("livesLost").GetInt32().ShouldBe(3);
        refused.Json.GetProperty("state").GetProperty("reconstitutionsToday").GetInt32().ShouldBe(3);

        // A colleague still has three, and the other Departments got the same cut.
        (await IncidentAsync(host, HrHost.RocketSkates, "otto-brakes", session)).GetProperty("livesLeft").GetInt32().ShouldBe(2);
        (await IncidentAsync(host, HrHost.TunnelPainting, "walter-wall", session)).GetProperty("livesLeft").GetInt32().ShouldBe(2);

        // The restore gives the nine lives back, less the three that are lost.
        HrHost.Configure(host, HrHost.ToonDayHr, Lives, 9);
        var restored = await IncidentAsync(host, HrHost.RocketSkates, "axel-rate", session);
        (restored.GetProperty("livesLost").GetInt32(), restored.GetProperty("livesLeft").GetInt32()).ShouldBe((4, 5));
    }

    // More losses than the new number of lives: nothing is left, and never less than nothing.
    [Fact]
    public async Task AnEmployeeWhoLostMoreThanTheNewNumberOfLives_HasNoneLeft()
    {
        await using var host = await HrHost.StartAsync();
        var session = Guid.NewGuid();

        for (var loss = 1; loss <= 4; loss++)
        {
            await IncidentAsync(host, HrHost.RocketSkates, "crash-landon", session);
        }

        HrHost.Configure(host, HrHost.ToonDayHr, Lives, 3);
        var refused = await host.PostAsync(HrHost.Incidents(HrHost.RocketSkates), new { employee = "crash-landon" }, session);

        refused.Json.GetProperty("outcome").GetString().ShouldBe("Refused");
        refused.Json.GetProperty("reason").GetString().ShouldBe(HrApp.OutOfLives);
    }

    // HammockHR tracks no survival at all: the settings are absent there, and an incident is refused.
    [Fact]
    public async Task HammockHr_Refuses_BecauseItCountsNoLives()
    {
        await using var host = await HrHost.StartAsync();

        var answer = await host.PostAsync(HrHost.Incidents(HrHost.TalentAcquisition), new { employee = "van-parker" }, Guid.NewGuid());

        answer.Status.ShouldBe(HttpStatusCode.OK);
        answer.Text.ShouldBe(
            $$"""{"outcome":"Refused","reason":"Nobody counts lives here. Everybody is expected to make do with one.","state":{{HrHost.TalentAcquisitionRoster}},"now":"2026-12-01T10:00:00Z"}""");
        Sessions.Count(host).ShouldBe(0);
    }

    // Refused where survival.enabled is not true: switched off, or something that is no yes.
    [Theory]
    [InlineData(false)]
    [InlineData("soon")]
    public async Task ToonDayHr_Refuses_WhileItsConfigurationSwitchesSurvivalTrackingOff(object value)
    {
        await using var host = await HrHost.StartAsync();
        var session = Guid.NewGuid();
        await IncidentAsync(host, HrHost.AnvilLogistics, "hugo-first", session);

        HrHost.Configure(host, HrHost.ToonDayHr, Enabled, Newtonsoft.Json.Linq.JToken.FromObject(value));
        var refused = await host.PostAsync(HrHost.Incidents(HrHost.AnvilLogistics), new { employee = "hugo-first" }, session);

        refused.Status.ShouldBe(HttpStatusCode.OK);
        refused.Json.GetProperty("outcome").GetString().ShouldBe("Refused");
        refused.Json.GetProperty("reason").GetString().ShouldBe("Survival tracking is switched off here. Incidents still happen; nobody writes them down.");

        // The state is the visitor's as it was: one life lost before the switch.
        refused.Json.GetProperty("state").GetProperty("employees")[3].GetProperty("livesLost").GetInt32().ShouldBe(1);
        refused.Json.GetProperty("state").GetProperty("reconstitutionsToday").GetInt32().ShouldBe(1);

        var survival = (await host.TenantAsync(HrHost.AnvilLogistics)).GetProperty("settings").GetProperty("survival");
        (JsonValues.Has(survival, "enabled") && survival.GetProperty("enabled").GetBoolean()).ShouldBeFalse();

        // Switched on again, the count goes on.
        HrHost.Configure(host, HrHost.ToonDayHr, Enabled, true);
        (await IncidentAsync(host, HrHost.AnvilLogistics, "hugo-first", session)).GetProperty("livesLost").GetInt32().ShouldBe(2);
    }

    // Anvil Logistics puts three employees a day back together. The fourth incident of a session is refused, whoever
    // it hits, until the AppUsage allows more.
    [Fact]
    public async Task TheReconstitutionsOfADay_EndAtTheTenantsLimit()
    {
        await using var host = await HrHost.StartAsync();
        var session = Guid.NewGuid();

        await IncidentAsync(host, HrHost.AnvilLogistics, "ann-vill", session);
        await IncidentAsync(host, HrHost.AnvilLogistics, "luke-downe", session);
        await IncidentAsync(host, HrHost.AnvilLogistics, "ann-vill", session);
        var refused = await host.PostAsync(HrHost.Incidents(HrHost.AnvilLogistics), new { employee = "miles-below" }, session);

        refused.Status.ShouldBe(HttpStatusCode.OK);
        refused.Json.GetProperty("outcome").GetString().ShouldBe("Refused");
        refused.Json.GetProperty("reason").GetString().ShouldBe("The reconstitution desk has reached its limit for today. Please stay in one piece until tomorrow.");
        refused.Json.GetProperty("state").GetProperty("reconstitutionsToday").GetInt32().ShouldBe(3);
        refused.Json.GetProperty("state").GetProperty("employees").EnumerateArray().Select(employee => employee.GetProperty("livesLost").GetInt32()).ShouldBe([2, 1, 0, 0]);

        // The limit is per tenant and per visitor.
        (await IncidentAsync(host, HrHost.RocketSkates, "axel-rate", session)).GetProperty("livesLeft").GetInt32().ShouldBe(8);
        (await IncidentAsync(host, HrHost.AnvilLogistics, "miles-below", Guid.NewGuid())).GetProperty("livesLeft").GetInt32().ShouldBe(8);

        HrHost.Configure(host, HrHost.AnvilLogistics, MaxPerDay, 5);
        var done = await host.PostAsync(HrHost.Incidents(HrHost.AnvilLogistics), new { employee = "miles-below" }, session);

        done.Json.GetProperty("outcome").GetString().ShouldBe("Done");
        done.Json.GetProperty("result").GetProperty("method").GetString().ShouldBe("accordion-shake");
        done.Json.GetProperty("state").GetProperty("reconstitutionsToday").GetInt32().ShouldBe(4);
    }

    // Tunnel Painting names no limit of its own and has the three of the Application; five in Rocket Skates.
    [Theory]
    [InlineData(HrHost.TunnelPainting, "dee-tour", 3)]
    [InlineData(HrHost.RocketSkates, "cliff-hanger", 5)]
    public async Task TheLimitOfADay_IsTheTenants(string tenant, string employee, int maxPerDay)
    {
        await using var host = await HrHost.StartAsync();
        var session = Guid.NewGuid();

        for (var count = 1; count <= maxPerDay; count++)
        {
            await IncidentAsync(host, tenant, employee, session);
        }

        var refused = await host.PostAsync(HrHost.Incidents(tenant), new { employee }, session);

        refused.Json.GetProperty("outcome").GetString().ShouldBe("Refused");
        refused.Json.GetProperty("reason").GetString().ShouldBe(HrApp.ReconstitutionLimitReached);
    }

    [Fact]
    public async Task ALimitOfZero_RefusesTheFirstIncident_AndStartsNoSession()
    {
        await using var host = await HrHost.StartAsync();
        HrHost.Configure(host, HrHost.AnvilLogistics, MaxPerDay, 0);

        var refused = await host.PostAsync(HrHost.Incidents(HrHost.AnvilLogistics), new { employee = "ann-vill" }, Guid.NewGuid());

        refused.Text.ShouldBe(
            $$"""{"outcome":"Refused","reason":"{{HrApp.ReconstitutionLimitReached}}","state":{{HrHost.AnvilLogisticsRoster}},"now":"2026-12-01T10:01:01Z"}""");
        Sessions.Count(host).ShouldBe(0);
    }

    // A number of lives that is no number is no life: the setting is absent, and nobody has one to lose.
    [Fact]
    public async Task WithoutANumberOfLives_NobodyHasOneToLose()
    {
        await using var host = await HrHost.StartAsync();
        HrHost.Configure(host, HrHost.ToonDayHr, Lives, "plenty");

        var survival = (await host.TenantAsync(HrHost.TunnelPainting)).GetProperty("settings").GetProperty("survival");
        var refused = await host.PostAsync(HrHost.Incidents(HrHost.TunnelPainting), new { employee = "matt-finish" }, Guid.NewGuid());

        JsonValues.Has(survival, "livesPerEmployee").ShouldBeFalse();
        refused.Json.GetProperty("outcome").GetString().ShouldBe("Refused");
        refused.Json.GetProperty("reason").GetString().ShouldBe(HrApp.OutOfLives);
    }

    [Fact]
    public async Task TheLosses_AreAVisitorsOwn_PerTenant()
    {
        await using var host = await HrHost.StartAsync();
        var session = Guid.NewGuid();
        var other = Guid.NewGuid();

        await IncidentAsync(host, HrHost.RocketSkates, "axel-rate", session);
        await IncidentAsync(host, HrHost.RocketSkates, "axel-rate", session);
        await IncidentAsync(host, HrHost.RocketSkates, "axel-rate", other);
        await IncidentAsync(host, HrHost.TunnelPainting, "matt-finish", session);

        var mine = await host.TenantsAsync(session);
        var theirs = await host.TenantsAsync(other);
        var nobodys = await host.TenantsAsync();

        mine[1].GetProperty("state").GetProperty("employees")[0].GetProperty("livesLost").GetInt32().ShouldBe(2);
        mine[1].GetProperty("state").GetProperty("reconstitutionsToday").GetInt32().ShouldBe(2);
        mine[2].GetProperty("state").GetProperty("reconstitutionsToday").GetInt32().ShouldBe(1);
        mine[0].GetProperty("state").GetRawText().ShouldBe(HrHost.AnvilLogisticsRoster);
        theirs[1].GetProperty("state").GetProperty("employees")[0].GetProperty("livesLost").GetInt32().ShouldBe(1);
        theirs[2].GetProperty("state").GetRawText().ShouldBe(HrHost.TunnelPaintingRoster);
        nobodys[1].GetProperty("state").GetRawText().ShouldBe(HrHost.RocketSkatesRoster);
        Sessions.Count(host).ShouldBe(3);
    }

    // An employee is one of the tenant's own roster. What was sent is neither kept nor answered, and a wrong input is
    // a wrong input also where the incident would be refused anyway.
    [Theory]
    [InlineData(HrHost.AnvilLogistics, "axel-rate")]
    [InlineData(HrHost.RocketSkates, "ann-vill")]
    [InlineData(HrHost.TalentAcquisition, "ann-vill")]
    [InlineData(HrHost.AnvilLogistics, "Ann-Vill")]
    [InlineData(HrHost.AnvilLogistics, " ann-vill")]
    [InlineData(HrHost.AnvilLogistics, "Ann Vill")]
    [InlineData(HrHost.AnvilLogistics, "")]
    [InlineData(HrHost.AnvilLogistics, "the coyote, who signed up himself")]
    public async Task AnEmployeeWhoIsNotOnTheTenantsRoster_Is400(string tenant, string employee)
    {
        await using var host = await HrHost.StartAsync();
        var session = Guid.NewGuid();

        var answer = await host.PostAsync(HrHost.Incidents(tenant), new { employee }, session);

        answer.Status.ShouldBe(HttpStatusCode.BadRequest);
        answer.IsProblem.ShouldBeTrue();
        answer.Code.ShouldBe("InvalidInput");
        answer.Json.GetProperty("detail").GetString().ShouldBe("An incident takes an employee: the id of one of state.employees of this tenant.");
        answer.Text.ShouldNotContain("coyote");
        Sessions.Count(host).ShouldBe(0);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"employee":null}""")]
    [InlineData("""{"employee":7}""")]
    [InlineData("""{"employees":["ann-vill"]}""")]
    [InlineData("""["ann-vill"]""")]
    [InlineData("ann-vill")]
    public async Task ABodyWithoutAnEmployee_Is400(string body)
    {
        await using var host = await HrHost.StartAsync();
        var request = new HttpRequestMessage(HttpMethod.Post, HrHost.Incidents(HrHost.AnvilLogistics)) { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") };

        var answer = await host.SendAsync(request, Guid.NewGuid().ToString());

        (answer.Status, answer.Code).ShouldBe((HttpStatusCode.BadRequest, "InvalidInput"));
        Sessions.Count(host).ShouldBe(0);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("coyote")]
    public async Task AnIncidentWithoutASession_Is400(string? session)
    {
        await using var host = await HrHost.StartAsync();

        var answer = await host.PostAsync(HrHost.Incidents(HrHost.AnvilLogistics), new { employee = "ann-vill" }, session);

        (answer.Status, answer.Code).ShouldBe((HttpStatusCode.BadRequest, "InvalidInput"));
    }

    // The result of an incident that must be done.
    private static async Task<JsonElement> IncidentAsync(ExhibitionAppHost host, string tenant, string employee, Guid session)
    {
        var answer = await host.PostAsync(HrHost.Incidents(tenant), new { employee }, session);

        answer.Status.ShouldBe(HttpStatusCode.OK);
        answer.Json.GetProperty("outcome").GetString().ShouldBe("Done", answer.Text);
        answer.Json.GetProperty("result").GetProperty("employee").GetString().ShouldBe(employee);

        return answer.Json.GetProperty("result");
    }
}
