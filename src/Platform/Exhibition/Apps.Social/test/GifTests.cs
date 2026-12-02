using System.Net;

using _42.Platform.Exhibition.Apps.Shared.UnitTests.Support;

using Newtonsoft.Json.Linq;

namespace _42.Platform.Exhibition.Apps.Social.UnitTests;

// POST /api/tenants/{key}/gifs: one of the workspace's favorites, while the workspace has GIFs and the channel's quota
// of the day is not used up. The quota is the channel's own: 10 in #doomsday-device-ux, 50 in #welcome-to-cypress-creek.
public class GifTests
{
    private const string Quota = "/appUsage/teamBuilding/gifQuotaPerDay";

    private static readonly string[] Favourites = ["thumbs-up", "volcano-high-five", "evil-laugh-but-friendly"];

    // The example of the contract: the first GIF of a visitor in #doomsday-device-ux.
    [Fact]
    public async Task TheFirstGif_IsPosted_AndNineRemain()
    {
        await using var host = await SocialHost.StartAsync();

        var answer = await host.PostAsync(SocialHost.Gifs(SocialHost.DoomsdayUx), new { gif = "thumbs-up" }, Guid.NewGuid());

        answer.Status.ShouldBe(HttpStatusCode.OK);
        answer.Text.ShouldBe(
            """{"outcome":"Done","result":{"gif":"thumbs-up","rating":"pg","postedToday":1,"quotaPerDay":10,"remaining":9},"state":{"startedAt":"2026-12-01T10:00:00Z","messages":[],"gifsToday":1,"votes":{"a":0,"b":0,"mine":null}},"now":"2026-12-01T10:00:00Z"}""");
    }

    [Theory]
    [InlineData("thumbs-up")]
    [InlineData("volcano-high-five")]
    [InlineData("evil-laugh-but-friendly")]
    public async Task EveryFavourite_CanBePosted(string gif)
    {
        await using var host = await SocialHost.StartAsync();

        var answer = await host.PostAsync(SocialHost.Gifs(SocialHost.TalentAcquisition), new { gif }, Guid.NewGuid());

        answer.Json.GetProperty("result").GetRawText().ShouldBe($$"""{"gif":"{{gif}}","rating":"pg","postedToday":1,"quotaPerDay":50,"remaining":49}""");
    }

    // The tenth GIF is the last one of the session in the channel. The other channel and the other visitors have
    // their own count.
    [Fact]
    public async Task TheEleventhGif_IsRefused_InThatChannelOnly()
    {
        await using var host = await SocialHost.StartAsync();
        var session = Guid.NewGuid();

        for (var index = 1; index <= 10; index++)
        {
            var posted = await host.PostAsync(SocialHost.Gifs(SocialHost.DoomsdayUx), new { gif = Favourites[index % Favourites.Length] }, session);

            posted.Json.GetProperty("outcome").GetString().ShouldBe("Done");
            posted.Json.GetProperty("result").GetProperty("postedToday").GetInt32().ShouldBe(index);
            posted.Json.GetProperty("result").GetProperty("remaining").GetInt32().ShouldBe(10 - index);
        }

        var refused = await host.PostAsync(SocialHost.Gifs(SocialHost.DoomsdayUx), new { gif = "thumbs-up" }, session);
        var otherChannel = await host.PostAsync(SocialHost.Gifs(SocialHost.TalentAcquisition), new { gif = "thumbs-up" }, session);
        var otherVisitor = await host.PostAsync(SocialHost.Gifs(SocialHost.DoomsdayUx), new { gif = "thumbs-up" }, Guid.NewGuid());

        refused.Status.ShouldBe(HttpStatusCode.OK);
        refused.Text.ShouldBe(
            """{"outcome":"Refused","reason":"The GIF quota of this channel is 10 a day, and you have posted 10. Use your words until tomorrow.","state":{"startedAt":"2026-12-01T10:00:00Z","messages":[],"gifsToday":10,"votes":{"a":0,"b":0,"mine":null}},"now":"2026-12-01T10:00:00Z"}""");
        otherChannel.Json.GetProperty("result").GetProperty("remaining").GetInt32().ShouldBe(49);
        otherVisitor.Json.GetProperty("result").GetProperty("remaining").GetInt32().ShouldBe(9);
        (await host.TenantAsync(SocialHost.DoomsdayUx, session)).GetProperty("state").GetProperty("gifsToday").GetInt32().ShouldBe(10);
    }

    // The scenario "gif-freeze": the quota of #doomsday-device-ux is set to zero on its AppUsage. That channel takes
    // no GIF from anybody, the other one keeps its 50, and after the restore the count of the session goes on.
    [Fact]
    public async Task AQuotaOfZero_FreezesTheGifs_OfThatChannelOnly()
    {
        await using var host = await SocialHost.StartAsync();
        var session = Guid.NewGuid();
        await host.PostAsync(SocialHost.Gifs(SocialHost.DoomsdayUx), new { gif = "thumbs-up" }, session);
        await host.PostAsync(SocialHost.Gifs(SocialHost.TalentAcquisition), new { gif = "thumbs-up" }, session);

        host.Stage.PatchConfiguration(SocialHost.DoomsdayUx, SocialHost.Replace(Quota, 0));
        host.Advance(ExhibitionAppHost.PastIdle);
        var frozen = await host.PostAsync(SocialHost.Gifs(SocialHost.DoomsdayUx), new { gif = "volcano-high-five" }, session);
        var newcomer = await host.PostAsync(SocialHost.Gifs(SocialHost.DoomsdayUx), new { gif = "volcano-high-five" }, Guid.NewGuid());
        var other = await host.PostAsync(SocialHost.Gifs(SocialHost.TalentAcquisition), new { gif = "volcano-high-five" }, session);

        frozen.Status.ShouldBe(HttpStatusCode.OK);
        frozen.Json.GetProperty("outcome").GetString().ShouldBe("Refused");
        frozen.Json.GetProperty("reason").GetString().ShouldBe("The GIF quota of this channel is 0 a day. No GIFs until the doomsday device ships.");
        frozen.Json.GetProperty("state").GetProperty("gifsToday").GetInt32().ShouldBe(1);
        newcomer.Text.ShouldBe(
            $$"""{"outcome":"Refused","reason":"The GIF quota of this channel is 0 a day. No GIFs until the doomsday device ships.","state":{{SocialHost.EmptyState}},"now":"2026-12-01T10:01:01Z"}""");
        other.Json.GetProperty("result").GetRawText().ShouldBe("""{"gif":"volcano-high-five","rating":"pg","postedToday":2,"quotaPerDay":50,"remaining":48}""");

        (await host.TenantAsync(SocialHost.DoomsdayUx)).GetProperty("settings").GetProperty("gifs").GetProperty("quotaPerDay").GetInt32().ShouldBe(0);
        (await host.TenantAsync(SocialHost.TalentAcquisition)).GetProperty("settings").GetProperty("gifs").GetProperty("quotaPerDay").GetInt32().ShouldBe(50);

        host.Stage.PatchConfiguration(SocialHost.DoomsdayUx, SocialHost.Replace(Quota, 10));
        host.Advance(ExhibitionAppHost.PastIdle);
        var thawed = await host.PostAsync(SocialHost.Gifs(SocialHost.DoomsdayUx), new { gif = "volcano-high-five" }, session);

        thawed.Json.GetProperty("result").GetRawText().ShouldBe("""{"gif":"volcano-high-five","rating":"pg","postedToday":2,"quotaPerDay":10,"remaining":8}""");
    }

    // A quota that drops below what the session posted already: the reason has both numbers.
    [Fact]
    public async Task AQuotaBelowWhatWasPosted_Refuses_WithBothNumbers()
    {
        await using var host = await SocialHost.StartAsync();
        var session = Guid.NewGuid();

        for (var index = 0; index < 3; index++)
        {
            await host.PostAsync(SocialHost.Gifs(SocialHost.DoomsdayUx), new { gif = "thumbs-up" }, session);
        }

        host.Stage.PatchConfiguration(SocialHost.DoomsdayUx, SocialHost.Replace(Quota, 2));
        host.Advance(ExhibitionAppHost.PastIdle);
        var refused = await host.PostAsync(SocialHost.Gifs(SocialHost.DoomsdayUx), new { gif = "thumbs-up" }, session);
        var newcomer = await host.PostAsync(SocialHost.Gifs(SocialHost.DoomsdayUx), new { gif = "thumbs-up" }, Guid.NewGuid());

        refused.Json.GetProperty("reason").GetString().ShouldBe("The GIF quota of this channel is 2 a day, and you have posted 3. Use your words until tomorrow.");
        newcomer.Json.GetProperty("result").GetProperty("remaining").GetInt32().ShouldBe(1);
    }

    // gifs.enabled is one value of the Solution: switched off there, no channel of the workspace takes a GIF.
    [Fact]
    public async Task AWorkspaceWithoutGifs_RefusesThemInEveryChannel()
    {
        await using var host = await SocialHost.StartAsync();
        var session = Guid.NewGuid();
        await host.PostAsync(SocialHost.Gifs(SocialHost.DoomsdayUx), new { gif = "thumbs-up" }, session);

        host.Stage.PatchConfiguration(SocialHost.Solution, SocialHost.Replace("/social/gifs/enabled", false));
        host.Advance(ExhibitionAppHost.PastIdle);

        foreach (var tenant in new[] { SocialHost.DoomsdayUx, SocialHost.TalentAcquisition })
        {
            var answer = await host.PostAsync(SocialHost.Gifs(tenant), new { gif = "thumbs-up" }, session);

            answer.Status.ShouldBe(HttpStatusCode.OK);
            answer.Json.GetProperty("outcome").GetString().ShouldBe("Refused");
            answer.Json.GetProperty("reason").GetString().ShouldBe("GIFs are switched off in this workspace. Please emote in writing.");
            answer.Json.TryGetProperty("result", out _).ShouldBeFalse();
            (await host.TenantAsync(tenant)).GetProperty("settings").GetProperty("gifs").GetProperty("enabled").GetBoolean().ShouldBeFalse();
        }

        // The refusals counted nothing.
        (await host.TenantAsync(SocialHost.DoomsdayUx, session)).GetProperty("state").GetProperty("gifsToday").GetInt32().ShouldBe(1);
        (await host.TenantAsync(SocialHost.TalentAcquisition, session)).GetProperty("state").GetRawText().ShouldBe(SocialHost.EmptyState);
    }

    // The favorites are the Application's and the rating is a key/value pair: a GIF follows both.
    [Fact]
    public async Task TheFavourites_AndTheRating_AreTheConfigurations()
    {
        await using var host = await SocialHost.StartAsync();
        var session = Guid.NewGuid();

        host.Stage.PatchConfiguration(SocialHost.ScorpioSlack, SocialHost.Replace("/social/gifs/favourites", new JArray("slow-clap", "thumbs-up")));
        host.Stage.SetKeyValue("globex.slack.giphyRating", "pg-13");
        host.Advance(ExhibitionAppHost.PastIdle);
        var added = await host.PostAsync(SocialHost.Gifs(SocialHost.DoomsdayUx), new { gif = "slow-clap" }, session);
        var removed = await host.PostAsync(SocialHost.Gifs(SocialHost.DoomsdayUx), new { gif = "volcano-high-five" }, session);

        added.Json.GetProperty("result").GetRawText().ShouldBe("""{"gif":"slow-clap","rating":"pg-13","postedToday":1,"quotaPerDay":10,"remaining":9}""");
        (removed.Status, removed.Code).ShouldBe((HttpStatusCode.BadRequest, "InvalidInput"));
        (await host.TenantAsync(SocialHost.TalentAcquisition)).GetProperty("settings").GetProperty("gifs").GetRawText().ShouldBe(
            """{"enabled":true,"rating":"pg-13","favourites":["slow-clap","thumbs-up"],"quotaPerDay":50}""");
    }

    // A channel whose document names no quota has none: the result says neither a quota nor what remains.
    [Fact]
    public async Task WithoutAQuota_TheGifsGoOn()
    {
        await using var host = await SocialHost.StartAsync(options =>
            options.Stage = stage => stage.PatchConfiguration(SocialHost.DoomsdayUx, SocialHost.Remove(Quota)));
        var session = Guid.NewGuid();

        await host.PostAsync(SocialHost.Gifs(SocialHost.DoomsdayUx), new { gif = "thumbs-up" }, session);
        var answer = await host.PostAsync(SocialHost.Gifs(SocialHost.DoomsdayUx), new { gif = "thumbs-up" }, session);

        answer.Json.GetProperty("result").GetRawText().ShouldBe("""{"gif":"thumbs-up","rating":"pg","postedToday":2}""");
        (await host.TenantAsync(SocialHost.DoomsdayUx)).GetProperty("settings").GetProperty("gifs").GetRawText().ShouldBe(
            """{"enabled":true,"rating":"pg","favourites":["thumbs-up","volcano-high-five","evil-laugh-but-friendly"]}""");
    }

    // A GIF is one of the workspace's own list. What was sent is neither kept nor answered.
    [Theory]
    [InlineData("evil-laugh")]
    [InlineData("Thumbs-Up")]
    [InlineData(" thumbs-up")]
    [InlineData("")]
    [InlineData("cat-falls-off-table")]
    [InlineData("https://gifs.example/anything.gif")]
    public async Task AGifThatIsNotAFavourite_Is400(string gif)
    {
        await using var host = await SocialHost.StartAsync();
        var session = Guid.NewGuid();

        var answer = await host.PostAsync(SocialHost.Gifs(SocialHost.DoomsdayUx), new { gif }, session);

        answer.Status.ShouldBe(HttpStatusCode.BadRequest);
        answer.IsProblem.ShouldBeTrue();
        answer.Code.ShouldBe("InvalidInput");
        answer.Json.GetProperty("detail").GetString().ShouldBe("A GIF is one of gifs.favourites of this tenant's settings.");
        Sessions.Count(host).ShouldBe(0);
        (await host.TenantAsync(SocialHost.DoomsdayUx, session)).GetProperty("state").GetProperty("gifsToday").GetInt32().ShouldBe(0);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"gif":null}""")]
    [InlineData("""{"gif":1}""")]
    [InlineData("""{"gifs":["thumbs-up"]}""")]
    [InlineData("thumbs-up")]
    public async Task ABodyWithoutAGif_Is400(string body)
    {
        await using var host = await SocialHost.StartAsync();
        var request = new HttpRequestMessage(HttpMethod.Post, SocialHost.Gifs(SocialHost.DoomsdayUx)) { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") };

        var answer = await host.SendAsync(request, Guid.NewGuid().ToString());

        (answer.Status, answer.Code).ShouldBe((HttpStatusCode.BadRequest, "InvalidInput"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("henchman")]
    public async Task AGifWithoutASession_Is400(string? session)
    {
        await using var host = await SocialHost.StartAsync();

        var answer = await host.PostAsync(SocialHost.Gifs(SocialHost.DoomsdayUx), new { gif = "thumbs-up" }, session);

        (answer.Status, answer.Code).ShouldBe((HttpStatusCode.BadRequest, "InvalidInput"));
    }
}
