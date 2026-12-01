using System.Net;
using System.Text.Json;

using _42.Platform.Exhibition.Apps.Shared.UnitTests.Support;

namespace _42.Platform.Exhibition.Apps.Social.UnitTests;

// The two tenants of ScorpioSlack at the baseline of the stage: what the application makes of their configurations.
public class TenantTests
{
    private const string Application = """{"name":"ScorpioSlack","version":"7.0.1","workspace":"https://scorpio.globex.example"}""";
    private const string Branding = """{"primaryColor":"#7A2BD1","tagline":"We're a family. A very well-funded family."}""";
    private const string Support = """{"tier":"silver","responseMinutes":240}""";
    private const string Channels = """{"defaults":["#general","#random","#welcome-to-cypress-creek","#hammock-reservations","#world-domination"]}""";
    private const string Messages = """{"maxLength":4000,"editWindowMinutes":15}""";
    private const string Moderation = """{"profanityFilter":true}""";
    private const string Countdown = """{"title":"East Coast takeover","endsAt":"2026-12-08T10:00:00Z","message":"Only 7 days to go! (It is always 7 days to go.)"}""";
    private const string WelcomeMessage = "Hi there! Your Enterprise Social Network is now fully Globex-compliant. Help yourself to a cookie.";

    // The scorpion of reactions.default.
    private const string Scorpion = "\U0001F982";

    [Fact]
    public async Task ScorpioSlack_SaysWhoItIs()
    {
        await using var host = await SocialHost.StartAsync();

        var root = await host.GetAsync("/");
        var app = await host.GetAsync("/api/app");

        root.Status.ShouldBe(HttpStatusCode.OK);
        (root.Json.GetProperty("app").GetString(), root.Json.GetProperty("solution").GetString()).ShouldBe(("social", "rst.social"));
        root.Json.GetProperty("version").GetString().ShouldNotBeNullOrWhiteSpace();

        app.Status.ShouldBe(HttpStatusCode.OK);
        app.Json.GetProperty("app").GetString().ShouldBe("social");
        app.Json.GetProperty("solution").GetProperty("title").GetString().ShouldBe("Social");
        app.Json.GetProperty("stage").GetRawText().ShouldBe("""{"organization":"fourth-wall","project":"toons-and-tyrants","view":"stage"}""");
    }

    [Fact]
    public async Task TheTenants_AreTheTwoChannelsOfScorpioSlack()
    {
        await using var host = await SocialHost.StartAsync();

        var tenants = await host.TenantsAsync();

        tenants.Select(tenant => tenant.GetProperty("key").GetString()).ShouldBe([SocialHost.DoomsdayUx, SocialHost.TalentAcquisition]);
        tenants.Select(tenant => tenant.GetProperty("title").GetString()).ShouldBe(
            ["ScorpioSlack for Doomsday Device UX", "ScorpioSlack for Talent Acquisition"]);
        tenants.ShouldAllBe(tenant => tenant.GetProperty("status").GetString() == "Active"
            && tenant.GetProperty("company").GetString() == "globex"
            && tenant.GetProperty("application").GetString() == "social");
        tenants.ShouldAllBe(tenant => tenant.GetProperty("state").GetRawText() == SocialHost.EmptyState);
        tenants.Select(tenant => tenant.GetProperty("department").GetString()).ShouldBe(["doomsday-ux", "talent-acquisition"]);
        tenants.Select(tenant => tenant.GetProperty("labels").GetRawText()).ShouldBe(
            ["""["production","schema-validated","countdown"]""", """["production","schema-validated"]"""]);
    }

    // The channel with a poll, and with ten GIFs a day.
    [Fact]
    public async Task DoomsdayUx_IsAChannelWithAPoll()
    {
        await using var host = await SocialHost.StartAsync();

        var settings = (await host.TenantAsync(SocialHost.DoomsdayUx)).GetProperty("settings");

        Names(settings).ShouldBe(
        [
            "application", "branding", "support", "features",
            "channel", "members", "channels", "messages", "moderation", "gifs", "countdown", "pinned", "poll", "icebreaker", "reactions", "welcomeMessage",
        ]);
        settings.GetProperty("application").GetRawText().ShouldBe(Application);
        settings.GetProperty("branding").GetRawText().ShouldBe(Branding);
        settings.GetProperty("support").GetRawText().ShouldBe(Support);
        settings.GetProperty("features").EnumerateArray().Select(feature => feature.GetString()).ShouldBe(
        [
            "channels", "direct-messages", "presence", "sso", "hammock-mode", "world-domination", "team-gifs", "countdown-widget",
            "usability-lab", "design-reviews", "cupholder-polls",
        ]);
        settings.GetProperty("channel").GetString().ShouldBe("#doomsday-device-ux");
        settings.GetProperty("members").GetRawText().ShouldBe("12");
        settings.GetProperty("channels").GetRawText().ShouldBe(Channels);
        settings.GetProperty("messages").GetRawText().ShouldBe(Messages);
        settings.GetProperty("moderation").GetRawText().ShouldBe(Moderation);
        settings.GetProperty("gifs").GetRawText().ShouldBe(
            """{"enabled":true,"rating":"pg","favourites":["thumbs-up","volcano-high-five","evil-laugh-but-friendly"],"quotaPerDay":10}""");
        settings.GetProperty("countdown").GetRawText().ShouldBe(Countdown);
        settings.GetProperty("pinned").GetRawText().ShouldBe("""["Every doomsday device needs at least 4 cupholders."]""");
        settings.GetProperty("poll").GetRawText().ShouldBe("""{"enabled":true,"question":"Big red button or friendly teal toggle?"}""");
        settings.GetProperty("icebreaker").GetString().ShouldBe("Rate this launch button from 1 to apocalypse.");
        Names(settings.GetProperty("reactions")).ShouldBe(["default"]);
        settings.GetProperty("reactions").GetProperty("default").GetString().ShouldBe(Scorpion);
        settings.GetProperty("welcomeMessage").GetString().ShouldBe(WelcomeMessage);
    }

    // The same workspace, so the same rules and the same countdown. The channel is another one: no poll, which is
    // absent and not null, fifty GIFs a day, and its own pinned messages and icebreaker.
    [Fact]
    public async Task TalentAcquisition_IsAChannelWithoutAPoll()
    {
        await using var host = await SocialHost.StartAsync();

        var settings = (await host.TenantAsync(SocialHost.TalentAcquisition)).GetProperty("settings");

        Names(settings).ShouldBe(
        [
            "application", "branding", "support", "features",
            "channel", "members", "channels", "messages", "moderation", "gifs", "countdown", "pinned", "icebreaker", "reactions", "welcomeMessage",
        ]);
        settings.GetProperty("application").GetRawText().ShouldBe(Application);
        settings.GetProperty("branding").GetRawText().ShouldBe(Branding);
        settings.GetProperty("support").GetRawText().ShouldBe(Support);
        settings.GetProperty("features").EnumerateArray().Select(feature => feature.GetString()).ShouldBe(
        [
            "channels", "direct-messages", "presence", "sso", "hammock-mode", "world-domination", "team-gifs", "countdown-widget",
            "candidate-radar", "new-hire-onboarding",
        ]);
        settings.GetProperty("channel").GetString().ShouldBe("#welcome-to-cypress-creek");
        settings.GetProperty("members").GetRawText().ShouldBe("64");
        settings.GetProperty("channels").GetRawText().ShouldBe(Channels);
        settings.GetProperty("messages").GetRawText().ShouldBe(Messages);
        settings.GetProperty("moderation").GetRawText().ShouldBe(Moderation);
        settings.GetProperty("gifs").GetRawText().ShouldBe(
            """{"enabled":true,"rating":"pg","favourites":["thumbs-up","volcano-high-five","evil-laugh-but-friendly"],"quotaPerDay":50}""");
        settings.GetProperty("countdown").GetRawText().ShouldBe(Countdown);
        settings.GetProperty("pinned").GetRawText().ShouldBe(
            """["Welcome! The exits are decorative.","The hammock sign-up sheet is in #hammock-reservations."]""");
        settings.GetProperty("icebreaker").GetString().ShouldBe("Two truths and a doomsday device.");
        settings.GetProperty("reactions").GetProperty("default").GetString().ShouldBe(Scorpion);
        settings.GetProperty("welcomeMessage").GetString().ShouldBe(WelcomeMessage);
    }

    // The template of the countdown sets its end seven days from the read. So the end moves whenever the application
    // reads again, and nothing else of the settings does.
    [Fact]
    public async Task TheCountdown_EndsSevenDaysFromEveryRead()
    {
        await using var host = await SocialHost.StartAsync();
        var first = await host.TenantsAsync();

        host.Advance(ExhibitionAppHost.PastIdle);
        var later = await host.TenantsAsync();

        first.ShouldAllBe(tenant => tenant.GetProperty("settings").GetProperty("countdown").GetProperty("endsAt").GetString() == "2026-12-08T10:00:00Z");
        later.ShouldAllBe(tenant => tenant.GetProperty("settings").GetProperty("countdown").GetProperty("endsAt").GetString() == "2026-12-08T10:01:01Z");

        foreach (var (before, after) in first.Zip(later))
        {
            JsonValues.Differences(before.GetProperty("settings"), after.GetProperty("settings")).ShouldBe(["countdown.endsAt"]);
        }
    }

    // What the documents hold besides the settings stays in the documents: the application names what it reads.
    [Fact]
    public async Task TheSettings_AreNotTheDocument()
    {
        await using var host = await SocialHost.StartAsync();

        var tenants = await host.GetAsync("/api/tenants");
        var configuration = await host.GetAsync($"/api/tenants/{SocialHost.DoomsdayUx}/configuration");

        tenants.Text.ShouldNotContain("retentionDays");
        tenants.Text.ShouldNotContain("takeoverProgress");
        tenants.Text.ShouldNotContain("costCenter");
        configuration.Status.ShouldBe(HttpStatusCode.OK);
        configuration.Json.GetProperty("content").GetProperty("social").GetProperty("messages").GetProperty("retentionDays").GetInt32().ShouldBe(365);
        configuration.Json.GetProperty("content").GetProperty("appUsage").GetProperty("costCenter").GetString().ShouldBe("GX-DUX-666");
    }

    [Fact]
    public async Task ARead_StartsNoSession()
    {
        await using var host = await SocialHost.StartAsync();

        for (var index = 0; index < 30; index++)
        {
            var session = Guid.NewGuid();
            (await host.TenantsAsync(session)).ShouldAllBe(tenant => tenant.GetProperty("state").GetRawText() == SocialHost.EmptyState);
            (await host.GetAsync($"/api/tenants/{SocialHost.DoomsdayUx}/configuration", session)).Status.ShouldBe(HttpStatusCode.OK);
        }

        Sessions.Count(host).ShouldBe(0);
    }

    [Theory]
    [InlineData("exe.globex.social.anvil-logistics")]
    [InlineData("exe.globex.crm.talent-acquisition")]
    [InlineData("exe.acme.hr.rocket-skates")]
    [InlineData("usg.globex.social")]
    [InlineData("unt.social.casual-friday-enforcer")]
    public async Task AKeyThatIsNoTenantOfScorpioSlack_Is404_WithoutACallOfThePlatform(string key)
    {
        await using var host = await SocialHost.StartAsync();
        await host.TenantsAsync();
        host.Platform.ClearCalls();
        host.Advance(ExhibitionAppHost.PastIdle);

        var read = await host.GetAsync($"/api/tenants/{key}/configuration");
        var message = await host.PostAsync(SocialHost.Messages(key), new { message = CannedMessages.Cookies }, Guid.NewGuid());
        var gif = await host.PostAsync(SocialHost.Gifs(key), new { gif = "thumbs-up" }, Guid.NewGuid());
        var vote = await host.PostAsync(SocialHost.PollVotes(key), new { option = "a" }, Guid.NewGuid());

        foreach (var answer in new[] { read, message, gif, vote })
        {
            (answer.Status, answer.Code).ShouldBe((HttpStatusCode.NotFound, "TenantNotFound"));
        }

        host.Platform.Calls.ShouldBeEmpty();
    }

    private static string[] Names(JsonElement json)
    {
        return [.. json.EnumerateObject().Select(member => member.Name)];
    }
}
