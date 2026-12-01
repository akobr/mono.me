using System.Net;
using System.Text.Json;

using _42.Platform.Exhibition.Apps.Shared.UnitTests.Support;

namespace _42.Platform.Exhibition.Apps.Social.UnitTests;

// POST /api/tenants/{key}/messages: one of the five canned messages, posted as the workspace allows. The profanity
// filter masks the rude word of the rude one, and a message longer than messages.maxLength is refused.
public class MessageTests
{
    private const string Cookies = "Good morning, Cypress Creek! There are fresh cookies in the kitchen. Take two.";
    private const string Rude = "Which nincompoop parked a submarine in my spot again?";
    private const string Masked = "Which ********** parked a submarine in my spot again?";

    // The scorpion of reactions.default as an answer writes it: the two escapes of its surrogate pair.
    private const string Scorpion = @"\uD83E\uDD82";

    // The example of the contract: the first message of a visitor in #doomsday-device-ux.
    [Fact]
    public async Task TheFirstMessage_IsPostedInTheChannel_WithItsReaction()
    {
        await using var host = await SocialHost.StartAsync();

        var answer = await host.PostAsync(SocialHost.Messages(SocialHost.DoomsdayUx), new { message = "cookies" }, Guid.NewGuid());

        answer.Status.ShouldBe(HttpStatusCode.OK);
        answer.Text.ShouldBe(
            $$$"""{"outcome":"Done","result":{"id":"cookies","text":"{{{Cookies}}}","masked":false,"channel":"#doomsday-device-ux","reaction":"{{{Scorpion}}}"},"state":{"startedAt":"2026-12-01T10:00:00Z","messages":[{"id":"cookies","text":"{{{Cookies}}}","masked":false,"at":"2026-12-01T10:00:00Z"}],"gifsToday":0,"votes":{"a":0,"b":0,"mine":null}},"now":"2026-12-01T10:00:00Z"}""");
    }

    [Fact]
    public async Task AMessageOfTheOtherChannel_NamesThatChannel()
    {
        await using var host = await SocialHost.StartAsync();

        var answer = await host.PostAsync(SocialHost.Messages(SocialHost.TalentAcquisition), new { message = "hammock" }, Guid.NewGuid());

        answer.Json.GetProperty("result").GetRawText().ShouldBe(
            $$"""{"id":"hammock","text":"Has anyone seen my hammock? It was next to the reactor before the test launch.","masked":false,"channel":"#welcome-to-cypress-creek","reaction":"{{Scorpion}}"}""");
    }

    // moderation.profanityFilter is true in the Solution's own document, so both channels have it.
    [Theory]
    [InlineData(SocialHost.DoomsdayUx)]
    [InlineData(SocialHost.TalentAcquisition)]
    public async Task TheRudeWord_IsMasked_WhileTheFilterIsOn(string tenant)
    {
        await using var host = await SocialHost.StartAsync();

        var answer = await host.PostAsync(SocialHost.Messages(tenant), new { message = "submarine" }, Guid.NewGuid());

        answer.Status.ShouldBe(HttpStatusCode.OK);
        answer.Json.GetProperty("result").GetProperty("text").GetString().ShouldBe(Masked);
        answer.Json.GetProperty("result").GetProperty("masked").GetBoolean().ShouldBeTrue();
        answer.Json.GetProperty("state").GetProperty("messages").GetRawText().ShouldBe(
            $$"""[{"id":"submarine","text":"{{Masked}}","masked":true,"at":"2026-12-01T10:00:00Z"}]""");
        answer.Text.ShouldNotContain("nincompoop");
    }

    // The filter is one value of the Solution. Switched off there, the word goes through in both channels; a message
    // that was posted before keeps the text it was posted with.
    [Fact]
    public async Task TheRudeWord_GoesThrough_OnceTheConfigurationSwitchesTheFilterOff()
    {
        await using var host = await SocialHost.StartAsync();
        var session = Guid.NewGuid();
        await host.PostAsync(SocialHost.Messages(SocialHost.DoomsdayUx), new { message = "submarine" }, session);

        host.Stage.PatchConfiguration(SocialHost.Solution, SocialHost.Replace("/social/moderation/profanityFilter", false));
        host.Advance(ExhibitionAppHost.PastIdle);
        var first = await host.PostAsync(SocialHost.Messages(SocialHost.DoomsdayUx), new { message = "submarine" }, session);
        var second = await host.PostAsync(SocialHost.Messages(SocialHost.TalentAcquisition), new { message = "submarine" }, session);

        foreach (var answer in new[] { first, second })
        {
            answer.Json.GetProperty("result").GetProperty("text").GetString().ShouldBe(Rude);
            answer.Json.GetProperty("result").GetProperty("masked").GetBoolean().ShouldBeFalse();
        }

        first.Json.GetProperty("state").GetProperty("messages").EnumerateArray().Select(message => message.GetProperty("text").GetString()).ShouldBe([Masked, Rude]);
        first.Json.GetProperty("state").GetProperty("messages").EnumerateArray().Select(message => message.GetProperty("masked").GetBoolean()).ShouldBe([true, false]);
        (await host.TenantsAsync()).ShouldAllBe(tenant => tenant.GetProperty("settings").GetProperty("moderation").GetRawText() == """{"profanityFilter":false}""");

        // Switched on again, the filter works again.
        host.Stage.PatchConfiguration(SocialHost.Solution, SocialHost.Replace("/social/moderation/profanityFilter", true));
        host.Advance(ExhibitionAppHost.PastIdle);
        var third = await host.PostAsync(SocialHost.Messages(SocialHost.DoomsdayUx), new { message = "submarine" }, session);

        third.Json.GetProperty("result").GetProperty("text").GetString().ShouldBe(Masked);
    }

    // The filter masks only while the configuration says so: a workspace that says nothing about moderation has none.
    [Fact]
    public async Task WithoutAWordAboutModeration_NothingIsMasked()
    {
        await using var host = await SocialHost.StartAsync(options =>
            options.Stage = stage => stage.PatchConfiguration(SocialHost.Solution, SocialHost.Remove("/social/moderation")));

        var answer = await host.PostAsync(SocialHost.Messages(SocialHost.DoomsdayUx), new { message = "submarine" }, Guid.NewGuid());

        answer.Json.GetProperty("result").GetProperty("text").GetString().ShouldBe(Rude);
        answer.Json.GetProperty("result").GetProperty("masked").GetBoolean().ShouldBeFalse();
        JsonValues.Has((await host.TenantAsync(SocialHost.DoomsdayUx)).GetProperty("settings"), "moderation").ShouldBeFalse();
    }

    // Only the rude message has a word for the filter.
    [Theory]
    [InlineData("cookies")]
    [InlineData("hammock")]
    [InlineData("cupholders")]
    [InlineData("monologue")]
    public async Task APoliteMessage_IsNeverMasked(string message)
    {
        await using var host = await SocialHost.StartAsync();

        var answer = await host.PostAsync(SocialHost.Messages(SocialHost.DoomsdayUx), new { message }, Guid.NewGuid());

        answer.Status.ShouldBe(HttpStatusCode.OK);
        answer.Json.GetProperty("result").GetProperty("id").GetString().ShouldBe(message);
        answer.Json.GetProperty("result").GetProperty("text").GetString().ShouldBe(CannedMessages.Find(message)!.Text);
        answer.Json.GetProperty("result").GetProperty("masked").GetBoolean().ShouldBeFalse();
    }

    // messages.maxLength is 4000 in the data set, which takes every message. With a shorter one the long message is
    // refused, which is an answer and no error, and the short ones are posted as ever.
    [Fact]
    public async Task AMessageLongerThanTheWorkspaceTakes_IsRefused()
    {
        await using var host = await SocialHost.StartAsync();
        var session = Guid.NewGuid();
        (await host.PostAsync(SocialHost.Messages(SocialHost.DoomsdayUx), new { message = "monologue" }, session)).Json.GetProperty("outcome").GetString().ShouldBe("Done");

        host.Stage.PatchConfiguration(SocialHost.Solution, SocialHost.Replace("/social/messages/maxLength", 280));
        host.Advance(ExhibitionAppHost.PastIdle);
        var refused = await host.PostAsync(SocialHost.Messages(SocialHost.DoomsdayUx), new { message = "monologue" }, session);
        var other = await host.PostAsync(SocialHost.Messages(SocialHost.TalentAcquisition), new { message = "monologue" }, Guid.NewGuid());
        var posted = await host.PostAsync(SocialHost.Messages(SocialHost.DoomsdayUx), new { message = "cookies" }, session);

        refused.Status.ShouldBe(HttpStatusCode.OK);
        refused.Json.GetProperty("outcome").GetString().ShouldBe("Refused");
        refused.Json.GetProperty("reason").GetString().ShouldBe(
            "That message has 362 characters, and this workspace takes 280 at most. A channel is no place for a monologue.");
        refused.Json.TryGetProperty("result", out _).ShouldBeFalse();

        // The state is the visitor's as it was: the one monologue of before.
        refused.Json.GetProperty("state").GetProperty("messages").EnumerateArray().Select(message => message.GetProperty("id").GetString()).ShouldBe(["monologue"]);

        // The other channel inherits the same value, and a refusal starts no session there.
        other.Text.ShouldBe(
            $$"""{"outcome":"Refused","reason":"That message has 362 characters, and this workspace takes 280 at most. A channel is no place for a monologue.","state":{{SocialHost.EmptyState}},"now":"2026-12-01T10:01:01Z"}""");
        Sessions.Count(host).ShouldBe(1);

        posted.Json.GetProperty("outcome").GetString().ShouldBe("Done");
        posted.Json.GetProperty("state").GetProperty("messages").EnumerateArray().Select(message => message.GetProperty("id").GetString()).ShouldBe(["monologue", "cookies"]);
        (await host.TenantAsync(SocialHost.DoomsdayUx)).GetProperty("settings").GetProperty("messages").GetRawText().ShouldBe("""{"maxLength":280,"editWindowMinutes":15}""");
    }

    // A message of exactly the maximum is not longer than it.
    [Theory]
    [InlineData(78, "Done")]
    [InlineData(77, "Refused")]
    public async Task TheLimit_IsTheLengthOfTheText(int maxLength, string outcome)
    {
        await using var host = await SocialHost.StartAsync(options =>
            options.Stage = stage => stage.PatchConfiguration(SocialHost.Solution, SocialHost.Replace("/social/messages/maxLength", maxLength)));
        Cookies.Length.ShouldBe(78);

        var answer = await host.PostAsync(SocialHost.Messages(SocialHost.DoomsdayUx), new { message = "cookies" }, Guid.NewGuid());

        answer.Status.ShouldBe(HttpStatusCode.OK);
        answer.Json.GetProperty("outcome").GetString().ShouldBe(outcome);
    }

    [Fact]
    public async Task WithoutAMaximum_EveryMessageIsPosted()
    {
        await using var host = await SocialHost.StartAsync(options =>
            options.Stage = stage => stage.PatchConfiguration(SocialHost.Solution, SocialHost.Remove("/social/messages/maxLength")));

        var answer = await host.PostAsync(SocialHost.Messages(SocialHost.DoomsdayUx), new { message = "monologue" }, Guid.NewGuid());

        answer.Json.GetProperty("outcome").GetString().ShouldBe("Done");
        (await host.TenantAsync(SocialHost.DoomsdayUx)).GetProperty("settings").GetProperty("messages").GetRawText().ShouldBe("""{"editWindowMinutes":15}""");
    }

    [Fact]
    public async Task TheMessages_ArePerSession_AndPerTenant()
    {
        await using var host = await SocialHost.StartAsync();
        var session = Guid.NewGuid();
        var other = Guid.NewGuid();

        await host.PostAsync(SocialHost.Messages(SocialHost.DoomsdayUx), new { message = "cookies" }, session);
        await host.PostAsync(SocialHost.Messages(SocialHost.DoomsdayUx), new { message = "hammock" }, session);
        await host.PostAsync(SocialHost.Messages(SocialHost.TalentAcquisition), new { message = "cupholders" }, session);
        await host.PostAsync(SocialHost.Messages(SocialHost.DoomsdayUx), new { message = "monologue" }, other);

        (await IdsAsync(host, SocialHost.DoomsdayUx, session)).ShouldBe(["cookies", "hammock"]);
        (await IdsAsync(host, SocialHost.TalentAcquisition, session)).ShouldBe(["cupholders"]);
        (await IdsAsync(host, SocialHost.DoomsdayUx, other)).ShouldBe(["monologue"]);
        (await IdsAsync(host, SocialHost.TalentAcquisition, other)).ShouldBeEmpty();
        (await IdsAsync(host, SocialHost.DoomsdayUx, Guid.NewGuid())).ShouldBeEmpty();
        Sessions.Count(host).ShouldBe(3);
    }

    [Fact]
    public async Task TheState_KeepsTheLastTwentyMessages_OldestFirst()
    {
        await using var host = await SocialHost.StartAsync();
        var session = Guid.NewGuid();
        var ids = CannedMessages.All.Select(message => message.Id).ToList();
        JsonElement state = default;

        for (var index = 0; index < 23; index++)
        {
            host.Advance(TimeSpan.FromSeconds(1));
            state = (await host.PostAsync(SocialHost.Messages(SocialHost.DoomsdayUx), new { message = ids[index % ids.Count] }, session)).Json.GetProperty("state");
        }

        var messages = state.GetProperty("messages").EnumerateArray().ToList();

        messages.Count.ShouldBe(SocialApp.KeptMessages);
        messages.Select(message => message.GetProperty("id").GetString()).ShouldBe(Enumerable.Range(3, 20).Select(index => ids[index % ids.Count]));
        messages[0].GetProperty("at").GetString().ShouldBe("2026-12-01T10:00:04Z");
        messages[^1].GetProperty("at").GetString().ShouldBe("2026-12-01T10:00:23Z");
        state.GetProperty("startedAt").GetString().ShouldBe("2026-12-01T10:00:01Z");
        state.EnumerateObject().Select(member => member.Name).ShouldBe(["startedAt", "messages", "gifsToday", "votes"]);
        messages[0].EnumerateObject().Select(member => member.Name).ShouldBe(["id", "text", "masked", "at"]);
    }

    // A message is the id of one of the five. What was sent is neither kept nor answered, not even a text that is
    // word for word one of the canned ones.
    [Theory]
    [InlineData("rude")]
    [InlineData("Cookies")]
    [InlineData(" cookies")]
    [InlineData("")]
    [InlineData("nincompoop")]
    [InlineData("the henchman wrote this himself")]
    [InlineData(Cookies)]
    public async Task AMessageThatIsNotOnTheList_Is400(string message)
    {
        await using var host = await SocialHost.StartAsync();
        var session = Guid.NewGuid();

        var answer = await host.PostAsync(SocialHost.Messages(SocialHost.DoomsdayUx), new { message }, session);

        answer.Status.ShouldBe(HttpStatusCode.BadRequest);
        answer.IsProblem.ShouldBeTrue();
        answer.Code.ShouldBe("InvalidInput");
        answer.Json.GetProperty("detail").GetString().ShouldBe("A message is one of the canned ones: cookies, hammock, cupholders, submarine, monologue.");
        Sessions.Count(host).ShouldBe(0);
        (await IdsAsync(host, SocialHost.DoomsdayUx, session)).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"message":null}""")]
    [InlineData("""{"message":7}""")]
    [InlineData("""{"messages":["cookies"]}""")]
    [InlineData("""{"text":"cookies"}""")]
    [InlineData("cookies")]
    public async Task ABodyWithoutAMessage_Is400(string body)
    {
        await using var host = await SocialHost.StartAsync();
        var request = new HttpRequestMessage(HttpMethod.Post, SocialHost.Messages(SocialHost.DoomsdayUx)) { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") };

        var answer = await host.SendAsync(request, Guid.NewGuid().ToString());

        (answer.Status, answer.Code).ShouldBe((HttpStatusCode.BadRequest, "InvalidInput"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("henchman")]
    public async Task AMessageWithoutASession_Is400(string? session)
    {
        await using var host = await SocialHost.StartAsync();

        var answer = await host.PostAsync(SocialHost.Messages(SocialHost.DoomsdayUx), new { message = "cookies" }, session);

        (answer.Status, answer.Code).ShouldBe((HttpStatusCode.BadRequest, "InvalidInput"));
    }

    private static async Task<List<string?>> IdsAsync(ExhibitionAppHost host, string tenant, Guid session)
    {
        var state = (await host.TenantAsync(tenant, session)).GetProperty("state");
        return [.. state.GetProperty("messages").EnumerateArray().Select(message => message.GetProperty("id").GetString())];
    }
}
