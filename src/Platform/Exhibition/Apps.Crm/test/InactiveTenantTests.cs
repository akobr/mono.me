using System.Net;

using _42.Platform.Exhibition.Apps.Shared.UnitTests.Support;

using Newtonsoft.Json.Linq;

namespace _42.Platform.Exhibition.Apps.Crm.UnitTests;

// The scenario "contract-over": BoomDesk does not work for an AppUsage that is disabled, and shows it as it is.
public class InactiveTenantTests
{
    [Fact]
    public async Task ADisabledTenant_ShowsItsStatus_AndBothActionsAnswer409()
    {
        await using var host = await CrmHost.StartAsync();
        var session = Guid.NewGuid();
        await host.PostAsync(CrmHost.Tickets(CrmHost.RocketSkates), new { category = "failed-to-stop" }, session);

        host.Stage.PatchAnnotation(CrmHost.RocketSkates, new JObject { ["IsDisabled"] = true });
        host.Advance(ExhibitionAppHost.PastIdle);

        var ticket = await host.PostAsync(CrmHost.Tickets(CrmHost.RocketSkates), new { category = "failed-to-stop" }, session);
        var disruption = await host.PostAsync(CrmHost.TectonicDisruption(CrmHost.RocketSkates), null, session);

        foreach (var answer in new[] { ticket, disruption })
        {
            answer.Status.ShouldBe(HttpStatusCode.Conflict);
            answer.IsProblem.ShouldBeTrue();
            answer.Code.ShouldBe("TenantInactive");
            answer.Json.GetProperty("tenantStatus").GetString().ShouldBe("Disabled");
        }

        // The tenant is still listed, with its settings and the visitor's ticket of before.
        var tenant = await host.TenantAsync(CrmHost.RocketSkates, session);
        tenant.GetProperty("status").GetString().ShouldBe("Disabled");
        tenant.GetProperty("settings").GetProperty("tickets").GetProperty("prefix").GetString().ShouldBe("BOOM");
        tenant.GetProperty("state").GetProperty("tickets").GetArrayLength().ShouldBe(1);

        // The other Department of BoomDesk works as ever.
        (await host.TenantAsync(CrmHost.TunnelPainting)).GetProperty("status").GetString().ShouldBe("Active");
        (await host.PostAsync(CrmHost.Tickets(CrmHost.TunnelPainting), new { category = "paint-still-wet" }, session)).Status.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task ATenantThatIsEnabledAgain_WorksAgain_AndTheNumbersGoOn()
    {
        await using var host = await CrmHost.StartAsync();
        var session = Guid.NewGuid();
        await host.PostAsync(CrmHost.Tickets(CrmHost.RocketSkates), new { category = "failed-to-stop" }, session);

        host.Stage.PatchAnnotation(CrmHost.RocketSkates, new JObject { ["IsDisabled"] = true });
        host.Advance(ExhibitionAppHost.PastIdle);
        (await host.PostAsync(CrmHost.Tickets(CrmHost.RocketSkates), new { category = "failed-to-stop" }, session)).Status.ShouldBe(HttpStatusCode.Conflict);

        host.Stage.PatchAnnotation(CrmHost.RocketSkates, new JObject { ["IsDisabled"] = false });
        host.Advance(ExhibitionAppHost.PastIdle);
        var ticket = await host.PostAsync(CrmHost.Tickets(CrmHost.RocketSkates), new { category = "failed-to-stop" }, session);

        ticket.Status.ShouldBe(HttpStatusCode.OK);
        ticket.Json.GetProperty("result").GetProperty("number").GetString().ShouldBe("BOOM-000002");
    }

    // Without the baseline of the stage, the contract of Rocket Skates ends on 2027-04-01 in Phoenix.
    [Fact]
    public async Task ATenantWhoseContractEnded_IsExpired()
    {
        await using var host = await CrmHost.StartAsync(options => options.Baseline = false);
        (await host.TenantAsync(CrmHost.RocketSkates)).GetProperty("status").GetString().ShouldBe("Active");

        host.Advance(new DateTimeOffset(2027, 4, 1, 7, 0, 0, TimeSpan.Zero) - host.Clock.GetUtcNow());
        var answer = await host.PostAsync(CrmHost.Tickets(CrmHost.RocketSkates), new { category = "failed-to-stop" }, Guid.NewGuid());

        (answer.Status, answer.Code).ShouldBe((HttpStatusCode.Conflict, "TenantInactive"));
        answer.Json.GetProperty("tenantStatus").GetString().ShouldBe("Expired");
        (await host.TenantAsync(CrmHost.RocketSkates)).GetProperty("status").GetString().ShouldBe("Expired");
    }
}
