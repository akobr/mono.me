using System.Net;

using _42.Platform.Exhibition.Apps.Shared.UnitTests.Support;

using Newtonsoft.Json.Linq;

namespace _42.Platform.Exhibition.Apps.Hr.UnitTests;

// HR does not work for an AppUsage that is not in effect, and shows it as it is: listed, with its status, its
// settings and what the visitor did before.
public class InactiveTenantTests
{
    [Fact]
    public async Task ADisabledTenant_ShowsItsStatus_AndBothActionsAnswer409()
    {
        await using var host = await HrHost.StartAsync();
        var session = Guid.NewGuid();
        await host.PostAsync(HrHost.Incidents(HrHost.RocketSkates), new { employee = "axel-rate" }, session);
        await host.PostAsync(HrHost.LeaveRequests(HrHost.RocketSkates), new { employee = "axel-rate", days = 4 }, session);

        host.Stage.PatchAnnotation(HrHost.RocketSkates, new JObject { ["IsDisabled"] = true });
        host.Advance(ExhibitionAppHost.PastIdle);

        var incident = await host.PostAsync(HrHost.Incidents(HrHost.RocketSkates), new { employee = "axel-rate" }, session);
        var leave = await host.PostAsync(HrHost.LeaveRequests(HrHost.RocketSkates), new { employee = "axel-rate", days = 4 }, session);

        foreach (var answer in new[] { incident, leave })
        {
            answer.Status.ShouldBe(HttpStatusCode.Conflict);
            answer.IsProblem.ShouldBeTrue();
            answer.Code.ShouldBe("TenantInactive");
            answer.Json.GetProperty("tenantStatus").GetString().ShouldBe("Disabled");
        }

        // The tenant is still listed, with its settings and what the visitor did before.
        var tenant = await host.TenantAsync(HrHost.RocketSkates, session);
        tenant.GetProperty("status").GetString().ShouldBe("Disabled");
        tenant.GetProperty("settings").GetProperty("survival").GetProperty("livesPerEmployee").GetInt32().ShouldBe(9);
        tenant.GetProperty("state").GetProperty("employees")[0].GetRawText().ShouldBe(
            """{"id":"axel-rate","name":"Axel Rate","role":"Test Pilot","livesLost":1,"leaveDaysTaken":4}""");

        // The other Departments of ToonDayHR, and HammockHR, work as ever.
        (await host.TenantsAsync()).Where(other => other.GetProperty("key").GetString() != HrHost.RocketSkates)
            .ShouldAllBe(other => other.GetProperty("status").GetString() == "Active");
        (await host.PostAsync(HrHost.Incidents(HrHost.TunnelPainting), new { employee = "dee-tour" }, session)).Status.ShouldBe(HttpStatusCode.OK);
        (await host.PostAsync(HrHost.LeaveRequests(HrHost.TalentAcquisition), new { employee = "sy-esta", days = 4 }, session)).Status.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task ATenantThatIsEnabledAgain_WorksAgain_AndTheCountsGoOn()
    {
        await using var host = await HrHost.StartAsync();
        var session = Guid.NewGuid();
        await host.PostAsync(HrHost.Incidents(HrHost.RocketSkates), new { employee = "axel-rate" }, session);

        host.Stage.PatchAnnotation(HrHost.RocketSkates, new JObject { ["IsDisabled"] = true });
        host.Advance(ExhibitionAppHost.PastIdle);
        (await host.PostAsync(HrHost.Incidents(HrHost.RocketSkates), new { employee = "axel-rate" }, session)).Status.ShouldBe(HttpStatusCode.Conflict);

        host.Stage.PatchAnnotation(HrHost.RocketSkates, new JObject { ["IsDisabled"] = false });
        host.Advance(ExhibitionAppHost.PastIdle);
        var incident = await host.PostAsync(HrHost.Incidents(HrHost.RocketSkates), new { employee = "axel-rate" }, session);

        incident.Status.ShouldBe(HttpStatusCode.OK);
        incident.Json.GetProperty("result").GetProperty("livesLost").GetInt32().ShouldBe(2);
        incident.Json.GetProperty("state").GetProperty("reconstitutionsToday").GetInt32().ShouldBe(2);
    }

    // An AppUsage that starts tomorrow, and one that ended a moment ago. The status follows the clock, not a read.
    [Theory]
    [InlineData("ValidFrom", "2026-12-02T00:00:00Z", "Scheduled")]
    [InlineData("ExpiresAt", "2026-12-01T10:05:00Z", "Expired")]
    public async Task ATenantOutsideItsDates_IsNotServed(string member, string date, string status)
    {
        await using var host = await HrHost.StartAsync(options => options.Stage = stage =>
            stage.PatchAnnotation(HrHost.TalentAcquisition, new JObject { [member] = date }));

        host.Advance(TimeSpan.FromMinutes(10));
        var incident = await host.PostAsync(HrHost.Incidents(HrHost.TalentAcquisition), new { employee = "sy-esta" }, Guid.NewGuid());
        var leave = await host.PostAsync(HrHost.LeaveRequests(HrHost.TalentAcquisition), new { employee = "sy-esta", days = 2 }, Guid.NewGuid());

        foreach (var answer in new[] { incident, leave })
        {
            (answer.Status, answer.Code).ShouldBe((HttpStatusCode.Conflict, "TenantInactive"));
            answer.Json.GetProperty("tenantStatus").GetString().ShouldBe(status);
        }

        (await host.TenantAsync(HrHost.TalentAcquisition)).GetProperty("status").GetString().ShouldBe(status);
        Sessions.Count(host).ShouldBe(0);
    }
}
