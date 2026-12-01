using System.Net;

using _42.Platform.Exhibition.Apps.Shared.UnitTests.Support;

using Newtonsoft.Json.Linq;

namespace _42.Platform.Exhibition.Apps.Crm.UnitTests;

// POST /api/tenants/{key}/tectonic-disruption: only LairForce CRM has the threat, and only while its configuration
// enables it. Otherwise the application refuses, which is an answer and no error.
public class TectonicDisruptionTests
{
    [Fact]
    public async Task LairForce_MovesThePlates_WithACannedResult()
    {
        await using var host = await CrmHost.StartAsync();
        host.Advance(TimeSpan.FromSeconds(2));

        var answer = await host.PostAsync(CrmHost.TectonicDisruption(CrmHost.TalentAcquisition), null, Guid.NewGuid());

        answer.Status.ShouldBe(HttpStatusCode.OK);
        answer.Text.ShouldBe(
            """{"outcome":"Done","result":{"magnitude":4.2,"platesMovedCentimeters":4,"message":"The plates moved four centimeters. Nobody was hurt, and everybody got the message."},"state":{"startedAt":"2026-12-01T10:00:02Z","tickets":[]},"now":"2026-12-01T10:00:02Z"}""");
    }

    [Theory]
    [InlineData(CrmHost.RocketSkates)]
    [InlineData(CrmHost.TunnelPainting)]
    public async Task BoomDesk_Refuses_BecauseItHasNoSuchThreat(string tenant)
    {
        await using var host = await CrmHost.StartAsync();

        var answer = await host.PostAsync(CrmHost.TectonicDisruption(tenant), null, Guid.NewGuid());

        answer.Status.ShouldBe(HttpStatusCode.OK);
        answer.Text.ShouldBe(
            """{"outcome":"Refused","reason":"This desk files tickets about things that fall. It does not move tectonic plates.","state":{"startedAt":null,"tickets":[]},"now":"2026-12-01T10:00:00Z"}""");
        Sessions.Count(host).ShouldBe(0);
    }

    [Fact]
    public async Task LairForce_Refuses_WhileItsConfigurationSwitchesTheThreatOff()
    {
        await using var host = await CrmHost.StartAsync();
        var session = Guid.NewGuid();
        (await host.PostAsync(CrmHost.TectonicDisruption(CrmHost.TalentAcquisition), null, session)).Json.GetProperty("outcome").GetString().ShouldBe("Done");

        host.Stage.PatchConfiguration("usg.globex.crm", [new JObject { ["op"] = "replace", ["path"] = "/crm/threats/tectonicDisruption/enabled", ["value"] = false }]);
        host.Advance(ExhibitionAppHost.PastIdle);
        var refused = await host.PostAsync(CrmHost.TectonicDisruption(CrmHost.TalentAcquisition), null, session);

        refused.Status.ShouldBe(HttpStatusCode.OK);
        refused.Json.GetProperty("outcome").GetString().ShouldBe("Refused");
        refused.Json.GetProperty("reason").GetString().ShouldBe("Tectonic disruption is switched off for this team. Try a friendly letter first.");
        refused.Json.TryGetProperty("result", out _).ShouldBeFalse();

        // The state is the visitor's as it was: started by the disruption that was done.
        refused.Json.GetProperty("state").GetRawText().ShouldBe("""{"startedAt":"2026-12-01T10:00:00Z","tickets":[]}""");
        (await host.TenantAsync(CrmHost.TalentAcquisition)).GetProperty("settings").GetProperty("threats").GetRawText().ShouldBe("""{"tectonicDisruption":false}""");
    }

    // A disruption is no ticket: the tickets and their numbers stay as they are.
    [Fact]
    public async Task ADisruption_LeavesTheTicketsAlone()
    {
        await using var host = await CrmHost.StartAsync();
        var session = Guid.NewGuid();

        await host.PostAsync(CrmHost.Tickets(CrmHost.TalentAcquisition), new { category = "spotted" }, session);
        var disruption = await host.PostAsync(CrmHost.TectonicDisruption(CrmHost.TalentAcquisition), null, session);
        var ticket = await host.PostAsync(CrmHost.Tickets(CrmHost.TalentAcquisition), new { category = "charmed" }, session);

        disruption.Json.GetProperty("state").GetProperty("tickets").GetArrayLength().ShouldBe(1);
        ticket.Json.GetProperty("result").GetProperty("number").GetString().ShouldBe("HIRE-000002");
    }
}
