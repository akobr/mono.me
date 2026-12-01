using System.Net;

using _42.Platform.Exhibition.Apps.Shared.UnitTests.Support;

using Newtonsoft.Json.Linq;

namespace _42.Platform.Exhibition.Apps.Social.UnitTests;

// POST /api/tenants/{key}/poll-votes: a vote for the option a or b, in a channel whose configuration runs a poll.
// A session has one vote, and a second vote moves it.
public class PollVoteTests
{
    private const string Question = "Big red button or friendly teal toggle?";
    private const string PollEnabled = "/social/polls/enabled";

    // The example of the contract: the first vote of a visitor in #doomsday-device-ux.
    [Fact]
    public async Task TheFirstVote_Counts()
    {
        await using var host = await SocialHost.StartAsync();

        var answer = await host.PostAsync(SocialHost.PollVotes(SocialHost.DoomsdayUx), new { option = "a" }, Guid.NewGuid());

        answer.Status.ShouldBe(HttpStatusCode.OK);
        answer.Text.ShouldBe(
            $$$"""{"outcome":"Done","result":{"option":"a","question":"{{{Question}}}","message":"Your vote is in. Hank Scorpio reads every one of them. He has people for that."},"state":{"startedAt":"2026-12-01T10:00:00Z","messages":[],"gifsToday":0,"votes":{"a":1,"b":0,"mine":"a"}},"now":"2026-12-01T10:00:00Z"}""");
    }

    [Fact]
    public async Task ASecondVote_MovesTheVote_AndAddsNone()
    {
        await using var host = await SocialHost.StartAsync();
        var session = Guid.NewGuid();
        await host.PostAsync(SocialHost.PollVotes(SocialHost.DoomsdayUx), new { option = "a" }, session);

        var changed = await host.PostAsync(SocialHost.PollVotes(SocialHost.DoomsdayUx), new { option = "b" }, session);
        var again = await host.PostAsync(SocialHost.PollVotes(SocialHost.DoomsdayUx), new { option = "b" }, session);
        var back = await host.PostAsync(SocialHost.PollVotes(SocialHost.DoomsdayUx), new { option = "a" }, session);

        changed.Json.GetProperty("result").GetRawText().ShouldBe(
            $$"""{"option":"b","previous":"a","question":"{{Question}}","message":"Vote changed. Nobody at Globex will ask why."}""");
        changed.Json.GetProperty("state").GetProperty("votes").GetRawText().ShouldBe("""{"a":0,"b":1,"mine":"b"}""");

        again.Json.GetProperty("outcome").GetString().ShouldBe("Done");
        again.Json.GetProperty("result").GetRawText().ShouldBe(
            $$"""{"option":"b","previous":"b","question":"{{Question}}","message":"You voted for that already. The enthusiasm is noted."}""");
        again.Json.GetProperty("state").GetProperty("votes").GetRawText().ShouldBe("""{"a":0,"b":1,"mine":"b"}""");

        back.Json.GetProperty("state").GetProperty("votes").GetRawText().ShouldBe("""{"a":1,"b":0,"mine":"a"}""");
        (await host.TenantAsync(SocialHost.DoomsdayUx, session)).GetProperty("state").GetProperty("votes").GetRawText().ShouldBe("""{"a":1,"b":0,"mine":"a"}""");
    }

    [Fact]
    public async Task EveryVisitor_HasAVoteOfTheirOwn()
    {
        await using var host = await SocialHost.StartAsync();
        var session = Guid.NewGuid();
        var other = Guid.NewGuid();

        await host.PostAsync(SocialHost.PollVotes(SocialHost.DoomsdayUx), new { option = "a" }, session);
        var answer = await host.PostAsync(SocialHost.PollVotes(SocialHost.DoomsdayUx), new { option = "b" }, other);

        answer.Json.GetProperty("result").TryGetProperty("previous", out _).ShouldBeFalse();
        answer.Json.GetProperty("state").GetProperty("votes").GetRawText().ShouldBe("""{"a":0,"b":1,"mine":"b"}""");
        (await host.TenantAsync(SocialHost.DoomsdayUx, session)).GetProperty("state").GetProperty("votes").GetRawText().ShouldBe("""{"a":1,"b":0,"mine":"a"}""");
        (await host.TenantAsync(SocialHost.DoomsdayUx, Guid.NewGuid())).GetProperty("state").GetProperty("votes").GetRawText().ShouldBe("""{"a":0,"b":0,"mine":null}""");
    }

    // #welcome-to-cypress-creek has no poll in its document. The application refuses, which is an answer and no error.
    [Theory]
    [InlineData("a")]
    [InlineData("b")]
    public async Task AChannelWithoutAPoll_Refuses(string option)
    {
        await using var host = await SocialHost.StartAsync();

        var answer = await host.PostAsync(SocialHost.PollVotes(SocialHost.TalentAcquisition), new { option }, Guid.NewGuid());

        answer.Status.ShouldBe(HttpStatusCode.OK);
        answer.Text.ShouldBe(
            $$"""{"outcome":"Refused","reason":"This channel runs no poll. Nobody asked, so nobody votes.","state":{{SocialHost.EmptyState}},"now":"2026-12-01T10:00:00Z"}""");
        Sessions.Count(host).ShouldBe(0);
    }

    // The poll is the channel's own value. Closed there, the vote of before stays where it was and nothing moves it.
    [Fact]
    public async Task APollThatTheConfigurationCloses_Refuses_AndKeepsTheVotes()
    {
        await using var host = await SocialHost.StartAsync();
        var session = Guid.NewGuid();
        await host.PostAsync(SocialHost.PollVotes(SocialHost.DoomsdayUx), new { option = "a" }, session);

        host.Stage.PatchConfiguration(SocialHost.DoomsdayUx, SocialHost.Replace(PollEnabled, false));
        host.Advance(ExhibitionAppHost.PastIdle);
        var refused = await host.PostAsync(SocialHost.PollVotes(SocialHost.DoomsdayUx), new { option = "b" }, session);

        refused.Status.ShouldBe(HttpStatusCode.OK);
        refused.Json.GetProperty("outcome").GetString().ShouldBe("Refused");
        refused.Json.GetProperty("reason").GetString().ShouldBe("The poll of this channel is closed. The decision was made without it.");
        refused.Json.TryGetProperty("result", out _).ShouldBeFalse();
        refused.Json.GetProperty("state").GetProperty("votes").GetRawText().ShouldBe("""{"a":1,"b":0,"mine":"a"}""");
        (await host.TenantAsync(SocialHost.DoomsdayUx)).GetProperty("settings").GetProperty("poll").GetRawText().ShouldBe(
            $$"""{"enabled":false,"question":"{{Question}}"}""");

        // Opened again, the vote moves again.
        host.Stage.PatchConfiguration(SocialHost.DoomsdayUx, SocialHost.Replace(PollEnabled, true));
        host.Advance(ExhibitionAppHost.PastIdle);
        var moved = await host.PostAsync(SocialHost.PollVotes(SocialHost.DoomsdayUx), new { option = "b" }, session);

        moved.Json.GetProperty("result").GetProperty("previous").GetString().ShouldBe("a");
        moved.Json.GetProperty("state").GetProperty("votes").GetRawText().ShouldBe("""{"a":0,"b":1,"mine":"b"}""");
    }

    // A poll that says nothing about being enabled is not enabled: only true opens it.
    [Fact]
    public async Task APollWithoutItsSwitch_IsClosed()
    {
        await using var host = await SocialHost.StartAsync(options =>
            options.Stage = stage => stage.PatchConfiguration(SocialHost.DoomsdayUx, SocialHost.Remove(PollEnabled)));

        var answer = await host.PostAsync(SocialHost.PollVotes(SocialHost.DoomsdayUx), new { option = "a" }, Guid.NewGuid());

        answer.Json.GetProperty("outcome").GetString().ShouldBe("Refused");
        answer.Json.GetProperty("reason").GetString().ShouldBe("The poll of this channel is closed. The decision was made without it.");
        (await host.TenantAsync(SocialHost.DoomsdayUx)).GetProperty("settings").GetProperty("poll").GetRawText().ShouldBe($$"""{"question":"{{Question}}"}""");
    }

    // A poll that the other channel gets by its configuration works there as in the first one.
    [Fact]
    public async Task AChannelThatGetsAPoll_TakesVotes()
    {
        await using var host = await SocialHost.StartAsync();
        var session = Guid.NewGuid();
        (await host.PostAsync(SocialHost.PollVotes(SocialHost.TalentAcquisition), new { option = "a" }, session)).Json.GetProperty("outcome").GetString().ShouldBe("Refused");

        var poll = new JObject { ["enabled"] = true, ["question"] = "Hammock or split-level home?" };
        host.Stage.PatchConfiguration(SocialHost.TalentAcquisition, [new JObject { ["op"] = "add", ["path"] = "/social/polls", ["value"] = poll }]);
        host.Advance(ExhibitionAppHost.PastIdle);
        var answer = await host.PostAsync(SocialHost.PollVotes(SocialHost.TalentAcquisition), new { option = "b" }, session);

        answer.Json.GetProperty("outcome").GetString().ShouldBe("Done");
        answer.Json.GetProperty("result").GetProperty("question").GetString().ShouldBe("Hammock or split-level home?");
        answer.Json.GetProperty("state").GetProperty("votes").GetRawText().ShouldBe("""{"a":0,"b":1,"mine":"b"}""");
    }

    // An option is a or b. An input that is neither is 400, also where the channel has no poll: the input is checked
    // before the configuration is asked.
    [Theory]
    [InlineData(SocialHost.DoomsdayUx, "c")]
    [InlineData(SocialHost.DoomsdayUx, "A")]
    [InlineData(SocialHost.DoomsdayUx, " a")]
    [InlineData(SocialHost.DoomsdayUx, "ab")]
    [InlineData(SocialHost.DoomsdayUx, "")]
    [InlineData(SocialHost.DoomsdayUx, "Big red button")]
    [InlineData(SocialHost.TalentAcquisition, "c")]
    public async Task AnOptionThatIsNeitherANorB_Is400(string tenant, string option)
    {
        await using var host = await SocialHost.StartAsync();
        var session = Guid.NewGuid();

        var answer = await host.PostAsync(SocialHost.PollVotes(tenant), new { option }, session);

        answer.Status.ShouldBe(HttpStatusCode.BadRequest);
        answer.IsProblem.ShouldBeTrue();
        answer.Code.ShouldBe("InvalidInput");
        answer.Json.GetProperty("detail").GetString().ShouldBe("A vote takes an option: a or b.");
        Sessions.Count(host).ShouldBe(0);
        (await host.TenantAsync(tenant, session)).GetProperty("state").GetProperty("votes").GetRawText().ShouldBe("""{"a":0,"b":0,"mine":null}""");
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"option":null}""")]
    [InlineData("""{"option":1}""")]
    [InlineData("""{"options":["a"]}""")]
    [InlineData("a")]
    public async Task ABodyWithoutAnOption_Is400(string body)
    {
        await using var host = await SocialHost.StartAsync();
        var request = new HttpRequestMessage(HttpMethod.Post, SocialHost.PollVotes(SocialHost.DoomsdayUx)) { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") };

        var answer = await host.SendAsync(request, Guid.NewGuid().ToString());

        (answer.Status, answer.Code).ShouldBe((HttpStatusCode.BadRequest, "InvalidInput"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("henchman")]
    public async Task AVoteWithoutASession_Is400(string? session)
    {
        await using var host = await SocialHost.StartAsync();

        var answer = await host.PostAsync(SocialHost.PollVotes(SocialHost.DoomsdayUx), new { option = "a" }, session);

        (answer.Status, answer.Code).ShouldBe((HttpStatusCode.BadRequest, "InvalidInput"));
    }
}
