using System.Net;

using _42.Platform.Exhibition.Apps.Shared.UnitTests.Support;

using Newtonsoft.Json.Linq;

namespace _42.Platform.Exhibition.Apps.Cad.UnitTests;

// LooneyCAD does not work for an AppUsage that is disabled, not started yet or expired, and shows it as it is. That
// is the only 409 of the application.
public class InactiveTenantTests
{
    [Fact]
    public async Task ADisabledTenant_ShowsItsStatus_AndASimulationAnswers409()
    {
        await using var host = await CadHost.StartAsync();
        var session = Guid.NewGuid();
        await CadHost.DropAsync(host, "anvil-1t", session);

        host.Stage.PatchAnnotation(CadHost.AnvilLogistics, new JObject { ["IsDisabled"] = true });
        host.Advance(ExhibitionAppHost.PastIdle);

        var simulation = await host.PostAsync(CadHost.Simulations, new { part = "anvil-1t" }, session);

        simulation.Status.ShouldBe(HttpStatusCode.Conflict);
        simulation.IsProblem.ShouldBeTrue();
        simulation.Code.ShouldBe("TenantInactive");
        simulation.Json.GetProperty("tenantStatus").GetString().ShouldBe("Disabled");

        // The tenant is still listed, with its settings, its job and the visitor's simulation of before.
        var tenant = await host.TenantAsync(CadHost.AnvilLogistics, session);
        tenant.GetProperty("status").GetString().ShouldBe("Disabled");
        tenant.GetProperty("settings").GetProperty("units").GetString().ShouldBe("imperial-ish");
        tenant.GetProperty("settings").GetProperty("job").GetProperty("onTimeout").GetString().ShouldBe("let-go");
        tenant.GetProperty("state").GetProperty("simulations").GetArrayLength().ShouldBe(1);
    }

    [Fact]
    public async Task ATenantThatIsEnabledAgain_WorksAgain_AndKeepsItsSimulations()
    {
        await using var host = await CadHost.StartAsync();
        var session = Guid.NewGuid();
        await CadHost.DropAsync(host, "anvil-1t", session);

        host.Stage.PatchAnnotation(CadHost.AnvilLogistics, new JObject { ["IsDisabled"] = true });
        host.Advance(ExhibitionAppHost.PastIdle);
        (await host.PostAsync(CadHost.Simulations, new { part = "safe" }, session)).Status.ShouldBe(HttpStatusCode.Conflict);

        host.Stage.PatchAnnotation(CadHost.AnvilLogistics, new JObject { ["IsDisabled"] = false });
        host.Advance(ExhibitionAppHost.PastIdle);
        var simulation = await host.PostAsync(CadHost.Simulations, new { part = "safe" }, session);

        simulation.Status.ShouldBe(HttpStatusCode.OK);
        simulation.Json.GetProperty("state").GetProperty("simulations").EnumerateArray().Select(item => item.GetProperty("part").GetString())
            .ShouldBe(["anvil-1t", "safe"]);
    }

    // The status moves with the clock: a contract that starts tomorrow, and one that ended an hour ago.
    [Theory]
    [InlineData("ValidFrom", "2026-12-02T10:00:00Z", "Scheduled")]
    [InlineData("ExpiresAt", "2026-12-01T09:00:00Z", "Expired")]
    public async Task ATenantOutsideItsDates_IsScheduledOrExpired_AndASimulationAnswers409(string member, string date, string status)
    {
        await using var host = await CadHost.StartAsync();

        host.Stage.PatchAnnotation(CadHost.AnvilLogistics, new JObject { [member] = date });
        host.Advance(ExhibitionAppHost.PastIdle);

        var simulation = await host.PostAsync(CadHost.Simulations, new { part = "anvil-1t" }, Guid.NewGuid());

        (simulation.Status, simulation.Code).ShouldBe((HttpStatusCode.Conflict, "TenantInactive"));
        simulation.Json.GetProperty("tenantStatus").GetString().ShouldBe(status);
        (await host.TenantAsync(CadHost.AnvilLogistics)).GetProperty("status").GetString().ShouldBe(status);
        Sessions.Count(host).ShouldBe(0);
    }
}
