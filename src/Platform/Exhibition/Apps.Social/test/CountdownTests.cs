using _42.Platform.Exhibition.Apps.Shared.UnitTests.Support;

using Newtonsoft.Json.Linq;

namespace _42.Platform.Exhibition.Apps.Social.UnitTests;

// The countdown of ScorpioSlack is a template on the Application, and the name of its target is a key/value pair of
// the view. No configuration of a channel holds it, and both channels show it.
public class CountdownTests
{
    private const string Target = "globex.takeover.target";

    // The scenario "west-coast": the pair changes, no configuration is written, and both channels count down to
    // another coast at their next read.
    [Fact]
    public async Task TheTitle_FollowsThePair_InBothChannels()
    {
        await using var host = await SocialHost.StartAsync();
        var versions = await VersionsAsync(host);
        (await TitlesAsync(host)).ShouldBe(["East Coast takeover", "East Coast takeover"]);

        host.Stage.SetKeyValue(Target, "West Coast").ShouldBeTrue();
        host.Advance(ExhibitionAppHost.PastIdle);

        (await TitlesAsync(host)).ShouldBe(["West Coast takeover", "West Coast takeover"]);
        (await host.TenantsAsync()).ShouldAllBe(tenant =>
            tenant.GetProperty("settings").GetProperty("countdown").GetProperty("message").GetString() == "Only 7 days to go! (It is always 7 days to go.)");

        // A pair is no configuration: the versions of the tenants' own documents stay.
        (await VersionsAsync(host)).ShouldBe(versions);

        host.Stage.SetKeyValue(Target, "East Coast").ShouldBeTrue();
        host.Advance(ExhibitionAppHost.PastIdle);

        (await TitlesAsync(host)).ShouldBe(["East Coast takeover", "East Coast takeover"]);
    }

    // Until the application reads again, it shows what it read: the change of the pair is not pushed.
    [Fact]
    public async Task TheTitle_ChangesAtTheNextRead_NotBefore()
    {
        await using var host = await SocialHost.StartAsync();
        await host.TenantsAsync();

        host.Stage.SetKeyValue(Target, "West Coast");
        host.Advance(TimeSpan.FromSeconds(10));

        (await TitlesAsync(host)).ShouldBe(["East Coast takeover", "East Coast takeover"]);

        host.Advance(ExhibitionAppHost.PastIdle);

        (await TitlesAsync(host)).ShouldBe(["West Coast takeover", "West Coast takeover"]);
    }

    // The end of the countdown is kept as the document writes it. A document that writes something that is no time
    // has no end, and the rest of the countdown stays.
    [Fact]
    public async Task AnEndThatIsNoTime_IsAbsent()
    {
        await using var host = await SocialHost.StartAsync(options =>
            options.Stage = stage => stage.PatchConfiguration(SocialHost.ScorpioSlack, SocialHost.Replace("/social/countdown/$definition/endsAt", "soon")));

        var countdown = (await host.TenantAsync(SocialHost.DoomsdayUx)).GetProperty("settings").GetProperty("countdown");

        countdown.GetRawText().ShouldBe("""{"title":"East Coast takeover","message":"Only 7 days to go! (It is always 7 days to go.)"}""");
    }

    // A workspace without a countdown: the setting is absent, and nothing else of the channel changes.
    [Fact]
    public async Task WithoutACountdown_TheSettingIsAbsent()
    {
        await using var host = await SocialHost.StartAsync(options =>
            options.Stage = stage => stage.PatchConfiguration(SocialHost.ScorpioSlack, SocialHost.Remove("/social/countdown")));

        var settings = (await host.TenantAsync(SocialHost.TalentAcquisition)).GetProperty("settings");

        JsonValues.Has(settings, "countdown").ShouldBeFalse();
        settings.GetProperty("channel").GetString().ShouldBe("#welcome-to-cypress-creek");
    }

    // The pinned messages are the channel's own, as many as its document has.
    [Fact]
    public async Task ThePinnedMessages_AreTheChannelsOwn()
    {
        await using var host = await SocialHost.StartAsync();

        host.Stage.PatchConfiguration(SocialHost.DoomsdayUx, SocialHost.Replace("/social/pinned", new JArray("Cupholder review at four.", "Bring your own cup.")));
        host.Advance(ExhibitionAppHost.PastIdle);

        (await host.TenantAsync(SocialHost.DoomsdayUx)).GetProperty("settings").GetProperty("pinned").GetRawText().ShouldBe(
            """["Cupholder review at four.","Bring your own cup."]""");
        (await host.TenantAsync(SocialHost.TalentAcquisition)).GetProperty("settings").GetProperty("pinned").GetArrayLength().ShouldBe(2);
    }

    private static async Task<List<string?>> TitlesAsync(ExhibitionAppHost host)
    {
        return [.. (await host.TenantsAsync()).Select(tenant => tenant.GetProperty("settings").GetProperty("countdown").GetProperty("title").GetString())];
    }

    private static async Task<List<int>> VersionsAsync(ExhibitionAppHost host)
    {
        return [.. (await host.TenantsAsync()).Select(tenant => tenant.GetProperty("read").GetProperty("version").GetInt32())];
    }
}
