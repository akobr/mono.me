using System.Net;
using System.Text.Json;

using _42.Platform.Exhibition.Apps.Shared.UnitTests.Support;

namespace _42.Platform.Exhibition.Apps.Hr.UnitTests;

// POST /api/tenants/{key}/leave-requests: leave is approved while an employee's days stay within the total of the
// tenant's configuration, and refused beyond it with the days that are left.
public class LeaveTests
{
    private const string BaseDays = "/hr/leave/baseDays";
    private const string TotalDays = "/hr/leave/totalDays";

    // The first request of a visitor in Anvil Logistics, whose total is 27: twenty base days and seven bonus days.
    [Fact]
    public async Task TheFirstRequest_IsApproved_AgainstTheTotalOfTheTenant()
    {
        await using var host = await HrHost.StartAsync();

        var answer = await host.PostAsync(HrHost.LeaveRequests(HrHost.AnvilLogistics), new { employee = "luke-downe", days = 5 }, Guid.NewGuid());

        answer.Status.ShouldBe(HttpStatusCode.OK);
        answer.Text.ShouldBe(
            """{"outcome":"Done","result":{"employee":"luke-downe","name":"Luke Downe","days":5,"leaveDaysTaken":5,"leaveDaysLeft":22,"totalDays":27,"message":"Approved. The calendar has been warned."},"state":{"startedAt":"2026-12-01T10:00:00Z","employees":[{"id":"ann-vill","name":"Ann Vill","role":"Senior Anvil Rigger","livesLost":0,"leaveDaysTaken":0},{"id":"luke-downe","name":"Luke Downe","role":"Ledge Inspector","livesLost":0,"leaveDaysTaken":5},{"id":"miles-below","name":"Miles Below","role":"Canyon Floor Surveyor","livesLost":0,"leaveDaysTaken":0},{"id":"hugo-first","name":"Hugo First","role":"Drop Zone Volunteer","livesLost":0,"leaveDaysTaken":0}],"reconstitutionsToday":0},"now":"2026-12-01T10:00:00Z"}""");
    }

    // Each tenant has its own total: the base of the Solution plus the bonus of its Application or AppUsage. Exactly
    // the total is fine, one day more is not.
    [Theory]
    [InlineData(HrHost.AnvilLogistics, "ann-vill", 27)]
    [InlineData(HrHost.RocketSkates, "axel-rate", 30)]
    [InlineData(HrHost.TunnelPainting, "matt-finish", 22)]
    [InlineData(HrHost.TalentAcquisition, "sy-esta", 35)]
    public async Task TheDays_StayWithinTheTotalOfTheTenant(string tenant, string employee, int total)
    {
        await using var host = await HrHost.StartAsync();
        var session = Guid.NewGuid();

        var tooMany = await host.PostAsync(HrHost.LeaveRequests(tenant), new { employee, days = total + 1 }, session);
        var all = await host.PostAsync(HrHost.LeaveRequests(tenant), new { employee, days = total }, session);
        var oneMore = await host.PostAsync(HrHost.LeaveRequests(tenant), new { employee, days = 1 }, session);

        tooMany.Status.ShouldBe(HttpStatusCode.OK);
        tooMany.Json.GetProperty("outcome").GetString().ShouldBe("Refused");
        tooMany.Json.GetProperty("reason").GetString().ShouldBe($"That is more leave than is left: {total} of {total} days.");
        tooMany.Json.GetProperty("state").GetProperty("startedAt").ValueKind.ShouldBe(JsonValueKind.Null);

        all.Json.GetProperty("outcome").GetString().ShouldBe("Done");
        all.Json.GetProperty("result").GetRawText().ShouldContain($"\"days\":{total},\"leaveDaysTaken\":{total},\"leaveDaysLeft\":0,\"totalDays\":{total},");

        oneMore.Json.GetProperty("outcome").GetString().ShouldBe("Refused");
        oneMore.Json.GetProperty("reason").GetString().ShouldBe($"That is more leave than is left: 0 of {total} days.");
    }

    // A refusal says the days that are left, and changes nothing.
    [Fact]
    public async Task ARequestBeyondTheTotal_IsRefused_WithTheDaysThatAreLeft()
    {
        await using var host = await HrHost.StartAsync();
        var session = Guid.NewGuid();

        (await LeaveAsync(host, HrHost.AnvilLogistics, "ann-vill", 20, session)).GetProperty("leaveDaysLeft").GetInt32().ShouldBe(7);
        (await LeaveAsync(host, HrHost.AnvilLogistics, "ann-vill", 5, session)).GetProperty("leaveDaysLeft").GetInt32().ShouldBe(2);

        var refused = await host.PostAsync(HrHost.LeaveRequests(HrHost.AnvilLogistics), new { employee = "ann-vill", days = 5 }, session);

        refused.Status.ShouldBe(HttpStatusCode.OK);
        refused.Json.GetProperty("outcome").GetString().ShouldBe("Refused");
        refused.Json.GetProperty("reason").GetString().ShouldBe("That is more leave than is left: 2 of 27 days.");
        refused.Json.TryGetProperty("result", out _).ShouldBeFalse();
        refused.Json.GetProperty("state").GetProperty("employees")[0].GetProperty("leaveDaysTaken").GetInt32().ShouldBe(25);

        (await LeaveAsync(host, HrHost.AnvilLogistics, "ann-vill", 1, session)).GetProperty("leaveDaysLeft").GetInt32().ShouldBe(1);
        (await host.PostAsync(HrHost.LeaveRequests(HrHost.AnvilLogistics), new { employee = "ann-vill", days = 2 }, session))
            .Json.GetProperty("reason").GetString().ShouldBe("That is more leave than is left: 1 of 27 days.");

        // The days are an employee's own.
        (await LeaveAsync(host, HrHost.AnvilLogistics, "hugo-first", 27, session)).GetProperty("leaveDaysLeft").GetInt32().ShouldBe(0);
    }

    // The scenario "more-leave": five more base days on the Solution, and the total grows by five in all four
    // tenants of both Applications. The settings show it, and a request that was refused is approved.
    [Fact]
    public async Task TheTotal_FollowsTheSolution_InTheSettingsAndInTheRequests()
    {
        await using var host = await HrHost.StartAsync();
        var session = Guid.NewGuid();
        await LeaveAsync(host, HrHost.AnvilLogistics, "miles-below", 25, session);
        await LeaveAsync(host, HrHost.TalentAcquisition, "dot-edline", 33, session);

        (await host.PostAsync(HrHost.LeaveRequests(HrHost.AnvilLogistics), new { employee = "miles-below", days = 5 }, session))
            .Json.GetProperty("reason").GetString().ShouldBe("That is more leave than is left: 2 of 27 days.");
        (await host.PostAsync(HrHost.LeaveRequests(HrHost.TalentAcquisition), new { employee = "dot-edline", days = 5 }, session))
            .Json.GetProperty("reason").GetString().ShouldBe("That is more leave than is left: 2 of 35 days.");

        HrHost.Configure(host, HrHost.Solution, BaseDays, 25);

        var tenants = await host.TenantsAsync(session);
        tenants.Select(tenant => tenant.GetProperty("settings").GetProperty("leave").GetProperty("baseDays").GetRawText()).ShouldBe(["25", "25", "25", "25"]);
        tenants.Select(tenant => tenant.GetProperty("settings").GetProperty("leave").GetProperty("totalDays").GetRawText()).ShouldBe(["32", "35", "27", "40"]);

        var acme = await LeaveAsync(host, HrHost.AnvilLogistics, "miles-below", 5, session);
        var globex = await LeaveAsync(host, HrHost.TalentAcquisition, "dot-edline", 5, session);

        (acme.GetProperty("leaveDaysTaken").GetInt32(), acme.GetProperty("leaveDaysLeft").GetInt32(), acme.GetProperty("totalDays").GetInt32()).ShouldBe((30, 2, 32));
        (globex.GetProperty("leaveDaysTaken").GetInt32(), globex.GetProperty("leaveDaysLeft").GetInt32(), globex.GetProperty("totalDays").GetInt32()).ShouldBe((38, 2, 40));

        // The restore: the total is 27 again, under the thirty days that are taken. Nothing is left, and nothing is
        // taken back.
        HrHost.Configure(host, HrHost.Solution, BaseDays, 20);
        var refused = await host.PostAsync(HrHost.LeaveRequests(HrHost.AnvilLogistics), new { employee = "miles-below", days = 1 }, session);

        refused.Json.GetProperty("outcome").GetString().ShouldBe("Refused");
        refused.Json.GetProperty("reason").GetString().ShouldBe("That is more leave than is left: 0 of 27 days.");
        refused.Json.GetProperty("state").GetProperty("employees")[2].GetProperty("leaveDaysTaken").GetInt32().ShouldBe(30);
    }

    // A total that is no number is no total: the setting is absent, and HR approves nothing.
    [Fact]
    public async Task WithoutATotal_NothingIsApproved()
    {
        await using var host = await HrHost.StartAsync();
        HrHost.Configure(host, HrHost.Solution, TotalDays, "as many as it takes");

        var leave = (await host.TenantAsync(HrHost.TalentAcquisition)).GetProperty("settings").GetProperty("leave");
        var refused = await host.PostAsync(HrHost.LeaveRequests(HrHost.TalentAcquisition), new { employee = "rhea-locate", days = 1 }, Guid.NewGuid());

        leave.GetRawText().ShouldBe("""{"baseDays":20,"bonusDays":15,"carryOver":true}""");
        refused.Status.ShouldBe(HttpStatusCode.OK);
        refused.Json.GetProperty("outcome").GetString().ShouldBe("Refused");
        refused.Json.GetProperty("reason").GetString().ShouldBe("The configuration of this tenant sets no total of leave, so nothing can be approved.");
        refused.Text.ShouldNotContain("as many as it takes");
        Sessions.Count(host).ShouldBe(0);
    }

    // Leave and lives are counted apart, for the same employee in the same state.
    [Fact]
    public async Task LeaveAndIncidents_DoNotTouchEachOther()
    {
        await using var host = await HrHost.StartAsync();
        var session = Guid.NewGuid();

        await LeaveAsync(host, HrHost.RocketSkates, "otto-brakes", 3, session);
        var incident = await host.PostAsync(HrHost.Incidents(HrHost.RocketSkates), new { employee = "otto-brakes" }, session);
        await LeaveAsync(host, HrHost.RocketSkates, "otto-brakes", 4, session);

        incident.Json.GetProperty("outcome").GetString().ShouldBe("Done");

        var state = (await host.TenantAsync(HrHost.RocketSkates, session)).GetProperty("state");
        state.GetProperty("startedAt").GetString().ShouldBe("2026-12-01T10:00:00Z");
        state.GetProperty("employees")[1].GetRawText().ShouldBe("""{"id":"otto-brakes","name":"Otto Brakes","role":"Brake Researcher","livesLost":1,"leaveDaysTaken":7}""");
        state.GetProperty("reconstitutionsToday").GetInt32().ShouldBe(1);
        state.EnumerateObject().Select(member => member.Name).ShouldBe(["startedAt", "employees", "reconstitutionsToday"]);
        Sessions.Count(host).ShouldBe(1);
    }

    // The days are a whole number from 1 to 60, as a JSON number, and the employee one of the tenant's roster.
    [Theory]
    [InlineData("""{"employee":"ann-vill","days":0}""")]
    [InlineData("""{"employee":"ann-vill","days":-3}""")]
    [InlineData("""{"employee":"ann-vill","days":61}""")]
    [InlineData("""{"employee":"ann-vill","days":4000000000}""")]
    [InlineData("""{"employee":"ann-vill","days":2.5}""")]
    [InlineData("""{"employee":"ann-vill","days":"2"}""")]
    [InlineData("""{"employee":"ann-vill","days":null}""")]
    [InlineData("""{"employee":"ann-vill","days":[2]}""")]
    [InlineData("""{"employee":"ann-vill"}""")]
    [InlineData("""{"days":2}""")]
    [InlineData("""{"employee":"axel-rate","days":2}""")]
    [InlineData("""{"employee":"Ann Vill","days":2}""")]
    [InlineData("""{"employee":null,"days":2}""")]
    [InlineData("{}")]
    [InlineData("two days, please")]
    public async Task ARequestThatIsNoEmployeeAndOneToSixtyDays_Is400(string body)
    {
        await using var host = await HrHost.StartAsync();
        var request = new HttpRequestMessage(HttpMethod.Post, HrHost.LeaveRequests(HrHost.AnvilLogistics)) { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") };

        var answer = await host.SendAsync(request, Guid.NewGuid().ToString());

        answer.Status.ShouldBe(HttpStatusCode.BadRequest);
        answer.IsProblem.ShouldBeTrue();
        answer.Code.ShouldBe("InvalidInput");
        Sessions.Count(host).ShouldBe(0);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(61)]
    public async Task DaysOutsideOneToSixty_SayWhatARequestTakes(int days)
    {
        await using var host = await HrHost.StartAsync();

        var answer = await host.PostAsync(HrHost.LeaveRequests(HrHost.TalentAcquisition), new { employee = "sy-esta", days }, Guid.NewGuid());

        (answer.Status, answer.Code).ShouldBe((HttpStatusCode.BadRequest, "InvalidInput"));
        answer.Json.GetProperty("detail").GetString().ShouldBe("A leave request takes an employee, the id of one of state.employees of this tenant, and days from 1 to 60.");
    }

    // Sixty days are a request that the application takes; whether they are approved is the tenant's total.
    [Fact]
    public async Task SixtyDays_AreARequest_ThatNoTenantOfTheSetApproves()
    {
        await using var host = await HrHost.StartAsync();

        var answer = await host.PostAsync(HrHost.LeaveRequests(HrHost.TalentAcquisition), new { employee = "sy-esta", days = HrApp.MaxLeaveDays }, Guid.NewGuid());

        answer.Status.ShouldBe(HttpStatusCode.OK);
        answer.Json.GetProperty("reason").GetString().ShouldBe("That is more leave than is left: 35 of 35 days.");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("coyote")]
    public async Task ARequestWithoutASession_Is400(string? session)
    {
        await using var host = await HrHost.StartAsync();

        var answer = await host.PostAsync(HrHost.LeaveRequests(HrHost.AnvilLogistics), new { employee = "ann-vill", days = 2 }, session);

        (answer.Status, answer.Code).ShouldBe((HttpStatusCode.BadRequest, "InvalidInput"));
    }

    // The result of a leave request that must be approved.
    private static async Task<JsonElement> LeaveAsync(ExhibitionAppHost host, string tenant, string employee, int days, Guid session)
    {
        var answer = await host.PostAsync(HrHost.LeaveRequests(tenant), new { employee, days }, session);

        answer.Status.ShouldBe(HttpStatusCode.OK);
        answer.Json.GetProperty("outcome").GetString().ShouldBe("Done", answer.Text);
        answer.Json.GetProperty("result").GetProperty("days").GetInt32().ShouldBe(days);

        return answer.Json.GetProperty("result");
    }
}
