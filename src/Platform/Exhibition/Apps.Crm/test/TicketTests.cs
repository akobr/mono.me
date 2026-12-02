using System.Net;
using System.Text.Json;

using _42.Platform.Exhibition.Apps.Shared.UnitTests.Support;

using Newtonsoft.Json.Linq;

namespace _42.Platform.Exhibition.Apps.Crm.UnitTests;

// POST /api/tenants/{key}/tickets: a ticket gets the next number of the session in the tenant, in the tenant's number
// format, and its priority, queue, escalation, minutes to respond and reply from the tenant's settings.
public class TicketTests
{
    private const string AutoReply = "We're sorry the product did not work as expected. Have you considered ordering a bigger one?";

    // The example of the contract: the first ticket of a visitor in Rocket Skates.
    [Fact]
    public async Task TheFirstTicket_IsNumberOne_WithEverythingTheConfigurationDecides()
    {
        await using var host = await CrmHost.StartAsync();

        var answer = await host.PostAsync(CrmHost.Tickets(CrmHost.RocketSkates), new { category = "failed-to-stop" }, Guid.NewGuid());

        answer.Status.ShouldBe(HttpStatusCode.OK);
        answer.Text.ShouldBe(
            $$"""{"outcome":"Done","result":{"number":"BOOM-000001","category":"failed-to-stop","priority":"critical","queue":"propulsion-incidents","escalateTo":"Rhoda Rocket","respondWithinMinutes":60,"autoReply":"{{AutoReply}}"},"state":{"startedAt":"2026-12-01T10:00:00Z","tickets":[{"number":"BOOM-000001","category":"failed-to-stop","priority":"critical","createdAt":"2026-12-01T10:00:00Z"}]},"now":"2026-12-01T10:00:00Z"}""");
    }

    // The ticket waits for the tenant's configuration, and the clock moves meanwhile. The answer is of one moment all
    // the same: the session starts when its first ticket is made, and that is now.
    [Fact]
    public async Task ATicketThatWaitedForTheConfiguration_HasOneMoment()
    {
        await using var host = await CrmHost.StartAsync();
        host.Platform.Hold(FakeStoryteller.ResolvedRoute);

        var caller = host.PostAsync(CrmHost.Tickets(CrmHost.RocketSkates), new { category = "failed-to-stop" }, Guid.NewGuid());
        await host.Platform.WaitForHeldAsync(1, TestContext.Current.CancellationToken);
        host.Advance(TimeSpan.FromSeconds(7));
        host.Platform.Release();
        var answer = await caller;

        answer.Status.ShouldBe(HttpStatusCode.OK);
        answer.Json.GetProperty("state").GetRawText().ShouldBe(
            """{"startedAt":"2026-12-01T10:00:07Z","tickets":[{"number":"BOOM-000001","category":"failed-to-stop","priority":"critical","createdAt":"2026-12-01T10:00:07Z"}]}""");
        answer.Json.GetProperty("now").GetString().ShouldBe("2026-12-01T10:00:07Z");
    }

    [Fact]
    public async Task TheNumbers_GoOnPerSession_AndPerTenant()
    {
        await using var host = await CrmHost.StartAsync();
        var session = Guid.NewGuid();
        var other = Guid.NewGuid();

        (await NumberAsync(host, CrmHost.RocketSkates, "failed-to-stop", session)).ShouldBe("BOOM-000001");
        (await NumberAsync(host, CrmHost.RocketSkates, "reached-orbit", session)).ShouldBe("BOOM-000002");
        (await NumberAsync(host, CrmHost.TunnelPainting, "paint-still-wet", session)).ShouldBe("BOOM-000001");
        (await NumberAsync(host, CrmHost.RocketSkates, "ignition-stuck", other)).ShouldBe("BOOM-000001");
        (await NumberAsync(host, CrmHost.RocketSkates, "ignition-stuck", session)).ShouldBe("BOOM-000003");
        (await NumberAsync(host, CrmHost.TalentAcquisition, "spotted", session)).ShouldBe("HIRE-000001");

        var tenant = await host.TenantAsync(CrmHost.RocketSkates, session);
        tenant.GetProperty("state").GetProperty("tickets").EnumerateArray().Select(ticket => ticket.GetProperty("number").GetString())
            .ShouldBe(["BOOM-000001", "BOOM-000002", "BOOM-000003"]);
        Sessions.Count(host).ShouldBe(4);
    }

    // The scenario "kaboom": the prefix of the Application changes, the number format follows it through a binding,
    // and the counter of the session goes on.
    [Fact]
    public async Task TheNumber_FollowsTheNumberFormatOfTheTenant()
    {
        await using var host = await CrmHost.StartAsync();
        var session = Guid.NewGuid();
        (await NumberAsync(host, CrmHost.RocketSkates, "failed-to-stop", session)).ShouldBe("BOOM-000001");

        host.Stage.PatchConfiguration("usg.acme.crm", Replace("/crm/tickets/prefix", "KABOOM"));
        host.Advance(ExhibitionAppHost.PastIdle);

        (await NumberAsync(host, CrmHost.RocketSkates, "failed-to-stop", session)).ShouldBe("KABOOM-000002");
        (await NumberAsync(host, CrmHost.TunnelPainting, "paint-still-wet", session)).ShouldBe("KABOOM-000001");
        (await NumberAsync(host, CrmHost.TalentAcquisition, "charmed", session)).ShouldBe("HIRE-000001");
    }

    [Fact]
    public async Task TheState_KeepsTheLastTenTickets_OldestFirst()
    {
        await using var host = await CrmHost.StartAsync();
        var session = Guid.NewGuid();
        JsonElement state = default;

        for (var index = 1; index <= 12; index++)
        {
            host.Advance(TimeSpan.FromSeconds(1));
            state = (await host.PostAsync(CrmHost.Tickets(CrmHost.RocketSkates), new { category = "reached-orbit" }, session)).Json.GetProperty("state");
        }

        var tickets = state.GetProperty("tickets").EnumerateArray().ToList();

        tickets.Count.ShouldBe(CrmApp.KeptTickets);
        tickets.Select(ticket => ticket.GetProperty("number").GetString()).ShouldBe(Enumerable.Range(3, 10).Select(number => $"BOOM-{number:000000}"));
        tickets[0].GetProperty("createdAt").GetString().ShouldBe("2026-12-01T10:00:03Z");
        tickets[^1].GetProperty("createdAt").GetString().ShouldBe("2026-12-01T10:00:12Z");
        state.GetProperty("startedAt").GetString().ShouldBe("2026-12-01T10:00:01Z");
        state.EnumerateObject().Select(member => member.Name).ShouldBe(["startedAt", "tickets"]);
    }

    // LairForce CRM has no queue, nobody to escalate to and no automatic reply: those members are absent.
    [Fact]
    public async Task ATicketOfLairForce_IsACandidateAtAStage()
    {
        await using var host = await CrmHost.StartAsync();

        var answer = await host.PostAsync(CrmHost.Tickets(CrmHost.TalentAcquisition), new { category = "hammock-assigned" }, Guid.NewGuid());

        answer.Status.ShouldBe(HttpStatusCode.OK);
        answer.Json.GetProperty("result").GetRawText().ShouldBe(
            """{"number":"HIRE-000001","category":"hammock-assigned","priority":"normal","respondWithinMinutes":5}""");
    }

    [Fact]
    public async Task ATicketOfTunnelPainting_HasTheDefaultPriority()
    {
        await using var host = await CrmHost.StartAsync();

        var answer = await host.PostAsync(CrmHost.Tickets(CrmHost.TunnelPainting), new { category = "train-came-out-of-painting" }, Guid.NewGuid());

        answer.Json.GetProperty("result").GetRawText().ShouldBe(
            $$"""{"number":"BOOM-000001","category":"train-came-out-of-painting","priority":"normal","queue":"illusion-incidents","escalateTo":"Vincent van Gopher","respondWithinMinutes":60,"autoReply":"{{AutoReply}}"}""");
    }

    // The scenario "slow-skates": the rule of Rocket Skates reads the top speed from the annotation of its Department.
    [Fact]
    public async Task ThePriority_FollowsTheRuleOfTheTenant()
    {
        await using var host = await CrmHost.StartAsync();
        var session = Guid.NewGuid();

        host.Stage.PatchAnnotation("cnt.acme.rocket-skates", new JObject { ["Values"] = new JObject { ["topSpeedKmh"] = 900 } });
        host.Advance(ExhibitionAppHost.PastIdle);
        var slow = await host.PostAsync(CrmHost.Tickets(CrmHost.RocketSkates), new { category = "failed-to-stop" }, session);

        host.Stage.PatchAnnotation("cnt.acme.rocket-skates", new JObject { ["Values"] = new JObject { ["topSpeedKmh"] = 1200 } });
        host.Advance(ExhibitionAppHost.PastIdle);
        var fast = await host.PostAsync(CrmHost.Tickets(CrmHost.RocketSkates), new { category = "failed-to-stop" }, session);

        slow.Json.GetProperty("result").GetProperty("priority").GetString().ShouldBe("high");
        fast.Json.GetProperty("result").GetProperty("priority").GetString().ShouldBe("critical");

        // A ticket keeps the priority it was made with.
        fast.Json.GetProperty("state").GetProperty("tickets").EnumerateArray().Select(ticket => ticket.GetProperty("priority").GetString()).ShouldBe(["high", "critical"]);
    }

    // A category is one of the tenant's own list. What was sent is neither kept nor answered.
    [Theory]
    [InlineData(CrmHost.RocketSkates, "paint-still-wet")]
    [InlineData(CrmHost.TunnelPainting, "failed-to-stop")]
    [InlineData(CrmHost.TalentAcquisition, "failed-to-stop")]
    [InlineData(CrmHost.RocketSkates, "Failed-To-Stop")]
    [InlineData(CrmHost.RocketSkates, " failed-to-stop")]
    [InlineData(CrmHost.RocketSkates, "")]
    [InlineData(CrmHost.RocketSkates, "the coyote wrote this himself")]
    public async Task ACategoryThatIsNotOnTheTenantsList_Is400(string tenant, string category)
    {
        await using var host = await CrmHost.StartAsync();
        var session = Guid.NewGuid();

        var answer = await host.PostAsync(CrmHost.Tickets(tenant), new { category }, session);

        answer.Status.ShouldBe(HttpStatusCode.BadRequest);
        answer.IsProblem.ShouldBeTrue();
        answer.Code.ShouldBe("InvalidInput");
        answer.Json.GetProperty("detail").GetString().ShouldBe("A ticket takes a category: one of tickets.categories of this tenant's settings.");
        Sessions.Count(host).ShouldBe(0);
        (await NumberAsync(host, CrmHost.RocketSkates, "failed-to-stop", session)).ShouldBe("BOOM-000001");
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"category":null}""")]
    [InlineData("""{"category":7}""")]
    [InlineData("""{"categories":["failed-to-stop"]}""")]
    [InlineData("failed-to-stop")]
    public async Task ABodyWithoutACategory_Is400(string body)
    {
        await using var host = await CrmHost.StartAsync();
        var request = new HttpRequestMessage(HttpMethod.Post, CrmHost.Tickets(CrmHost.RocketSkates)) { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") };

        var answer = await host.SendAsync(request, Guid.NewGuid().ToString());

        (answer.Status, answer.Code).ShouldBe((HttpStatusCode.BadRequest, "InvalidInput"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("coyote")]
    public async Task ATicketWithoutASession_Is400(string? session)
    {
        await using var host = await CrmHost.StartAsync();

        var answer = await host.PostAsync(CrmHost.Tickets(CrmHost.RocketSkates), new { category = "failed-to-stop" }, session);

        (answer.Status, answer.Code).ShouldBe((HttpStatusCode.BadRequest, "InvalidInput"));
    }

    private static async Task<string?> NumberAsync(ExhibitionAppHost host, string tenant, string category, Guid session)
    {
        var answer = await host.PostAsync(CrmHost.Tickets(tenant), new { category }, session);

        answer.Status.ShouldBe(HttpStatusCode.OK);
        answer.Json.GetProperty("outcome").GetString().ShouldBe("Done");
        answer.Json.GetProperty("result").GetProperty("category").GetString().ShouldBe(category);

        return answer.Json.GetProperty("result").GetProperty("number").GetString();
    }

    private static JArray Replace(string path, JToken value)
    {
        return [new JObject { ["op"] = "replace", ["path"] = path, ["value"] = value }];
    }
}
