using System.Net;

using _42.Platform.Exhibition.Apps.Shared.UnitTests.Support;

using Newtonsoft.Json.Linq;

namespace _42.Platform.Exhibition.Apps.Social.UnitTests;

// ScorpioSlack does not work for an AppUsage that is disabled or expired, and shows it as it is. That is the only
// 409 of the application: everything else that it will not do is a refusal.
public class InactiveTenantTests
{
    [Fact]
    public async Task ADisabledChannel_ShowsItsStatus_AndEveryActionAnswers409()
    {
        await using var host = await SocialHost.StartAsync();
        var session = Guid.NewGuid();
        await host.PostAsync(SocialHost.Messages(SocialHost.DoomsdayUx), new { message = "cookies" }, session);
        await host.PostAsync(SocialHost.Gifs(SocialHost.DoomsdayUx), new { gif = "thumbs-up" }, session);
        await host.PostAsync(SocialHost.PollVotes(SocialHost.DoomsdayUx), new { option = "a" }, session);

        host.Stage.PatchAnnotation(SocialHost.DoomsdayUx, new JObject { ["IsDisabled"] = true });
        host.Advance(ExhibitionAppHost.PastIdle);

        var message = await host.PostAsync(SocialHost.Messages(SocialHost.DoomsdayUx), new { message = "cookies" }, session);
        var gif = await host.PostAsync(SocialHost.Gifs(SocialHost.DoomsdayUx), new { gif = "thumbs-up" }, session);
        var vote = await host.PostAsync(SocialHost.PollVotes(SocialHost.DoomsdayUx), new { option = "b" }, session);

        foreach (var answer in new[] { message, gif, vote })
        {
            answer.Status.ShouldBe(HttpStatusCode.Conflict);
            answer.IsProblem.ShouldBeTrue();
            answer.Code.ShouldBe("TenantInactive");
            answer.Json.GetProperty("tenantStatus").GetString().ShouldBe("Disabled");
        }

        // The channel is still listed, with its settings and what the visitor did there before.
        var tenant = await host.TenantAsync(SocialHost.DoomsdayUx, session);
        tenant.GetProperty("status").GetString().ShouldBe("Disabled");
        tenant.GetProperty("settings").GetProperty("channel").GetString().ShouldBe("#doomsday-device-ux");
        tenant.GetProperty("state").GetProperty("messages").GetArrayLength().ShouldBe(1);
        tenant.GetProperty("state").GetProperty("gifsToday").GetInt32().ShouldBe(1);
        tenant.GetProperty("state").GetProperty("votes").GetRawText().ShouldBe("""{"a":1,"b":0,"mine":"a"}""");

        // The other channel of the workspace works as ever.
        (await host.TenantAsync(SocialHost.TalentAcquisition)).GetProperty("status").GetString().ShouldBe("Active");
        (await host.PostAsync(SocialHost.Messages(SocialHost.TalentAcquisition), new { message = "cookies" }, session)).Status.ShouldBe(HttpStatusCode.OK);
    }

    // An inactive tenant is 409 before anything of the input is looked at.
    [Fact]
    public async Task ADisabledChannel_Answers409_AlsoToAnInputThatIsNotOnTheList()
    {
        await using var host = await SocialHost.StartAsync(options =>
            options.Stage = stage => stage.PatchAnnotation(SocialHost.TalentAcquisition, new JObject { ["IsDisabled"] = true }));

        var message = await host.PostAsync(SocialHost.Messages(SocialHost.TalentAcquisition), new { message = "no such message" }, Guid.NewGuid());
        var vote = await host.PostAsync(SocialHost.PollVotes(SocialHost.TalentAcquisition), new { option = "a" }, Guid.NewGuid());

        (message.Status, message.Code).ShouldBe((HttpStatusCode.Conflict, "TenantInactive"));
        (vote.Status, vote.Code).ShouldBe((HttpStatusCode.Conflict, "TenantInactive"));
        Sessions.Count(host).ShouldBe(0);
    }

    [Fact]
    public async Task AChannelThatIsEnabledAgain_WorksAgain_AndItsCountsGoOn()
    {
        await using var host = await SocialHost.StartAsync();
        var session = Guid.NewGuid();
        await host.PostAsync(SocialHost.Gifs(SocialHost.DoomsdayUx), new { gif = "thumbs-up" }, session);

        host.Stage.PatchAnnotation(SocialHost.DoomsdayUx, new JObject { ["IsDisabled"] = true });
        host.Advance(ExhibitionAppHost.PastIdle);
        (await host.PostAsync(SocialHost.Gifs(SocialHost.DoomsdayUx), new { gif = "thumbs-up" }, session)).Status.ShouldBe(HttpStatusCode.Conflict);

        host.Stage.PatchAnnotation(SocialHost.DoomsdayUx, new JObject { ["IsDisabled"] = false });
        host.Advance(ExhibitionAppHost.PastIdle);
        var gif = await host.PostAsync(SocialHost.Gifs(SocialHost.DoomsdayUx), new { gif = "thumbs-up" }, session);

        gif.Status.ShouldBe(HttpStatusCode.OK);
        gif.Json.GetProperty("result").GetProperty("postedToday").GetInt32().ShouldBe(2);
    }

    // Without the baseline of the stage, the rollout of #doomsday-device-ux ends on 2027-12-21 in Cypress Creek, the
    // day the team has scheduled for the end of the world.
    [Fact]
    public async Task AChannelWhoseRolloutEnded_IsExpired()
    {
        await using var host = await SocialHost.StartAsync(options => options.Baseline = false);
        (await host.TenantAsync(SocialHost.DoomsdayUx)).GetProperty("status").GetString().ShouldBe("Active");

        host.Advance(new DateTimeOffset(2027, 12, 21, 6, 0, 0, TimeSpan.Zero) - host.Clock.GetUtcNow());
        var answer = await host.PostAsync(SocialHost.Messages(SocialHost.DoomsdayUx), new { message = "cookies" }, Guid.NewGuid());

        (answer.Status, answer.Code).ShouldBe((HttpStatusCode.Conflict, "TenantInactive"));
        answer.Json.GetProperty("tenantStatus").GetString().ShouldBe("Expired");
        (await host.TenantAsync(SocialHost.DoomsdayUx)).GetProperty("status").GetString().ShouldBe("Expired");
        (await host.TenantAsync(SocialHost.TalentAcquisition)).GetProperty("status").GetString().ShouldBe("Active");
    }

    // With the baseline, the channel outlives that day.
    [Fact]
    public async Task OnTheStage_TheChannelOutlivesTheEndOfTheWorld()
    {
        await using var host = await SocialHost.StartAsync();

        host.Advance(new DateTimeOffset(2028, 1, 1, 0, 0, 0, TimeSpan.Zero) - host.Clock.GetUtcNow());
        var answer = await host.PostAsync(SocialHost.Messages(SocialHost.DoomsdayUx), new { message = "cookies" }, Guid.NewGuid());

        answer.Status.ShouldBe(HttpStatusCode.OK);
        (await host.TenantAsync(SocialHost.DoomsdayUx)).GetProperty("status").GetString().ShouldBe("Active");
    }
}
