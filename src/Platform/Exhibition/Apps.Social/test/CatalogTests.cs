using _42.Platform.Exhibition.Apps.Shared.UnitTests.Support;

namespace _42.Platform.Exhibition.Apps.Social.UnitTests;

// What the Director's catalog promises of ScorpioSlack, and the fixture of the SPA's mock: both come from the running
// application, so neither can part from it unnoticed.
public class CatalogTests
{
    // The end of the countdown is seven days from every read, so a tenant that a scenario leaves alone still shows
    // another one.
    private const string CountdownEnd = "countdown.endsAt";

    public static TheoryData<string> Scenarios => new(CatalogEffects.ScenariosOf(SocialHost.App));

    // For every effect of the scenario that names ScorpioSlack: the baseline values before the write, the expected
    // ones after it, the baseline again after the restore, and the tenants listed as unchanged stay as they were.
    [Theory]
    [MemberData(nameof(Scenarios))]
    public async Task ScorpioSlack_ShowsWhatTheScenarioPromises(string scenario)
    {
        await using var host = await SocialHost.StartAsync();

        var problems = await CatalogEffects.CheckAsync(host, SocialHost.App, scenario, CountdownEnd);

        problems.ShouldBeEmpty();
    }

    [Fact]
    public void TheScenariosOfScorpioSlack_AreTheseTwo()
    {
        CatalogEffects.ScenariosOf(SocialHost.App).ShouldBe(["gif-freeze", "west-coast"]);
    }

    // src/Platform/Exhibition/ui/src/app/mock/fixtures/social.tenants.json is the answer of GET /api/tenants at the
    // baseline, with the clock at 2026-12-01T10:00:00Z: the countdown ends seven days later, on the second. When the
    // application changes on purpose: EXHIBITION_WRITE_FIXTURES=1, build again, and commit the file.
    [Fact]
    public async Task TheMocksTenants_AreTheAnswerOfScorpioSlack()
    {
        await using var host = await SocialHost.StartAsync();

        var problem = await MockFixtures.VerifyTenantsAsync(host, SocialHost.App);

        problem.ShouldBeNull();
    }

    // src/Platform/Exhibition/ui/src/app/mock/fixtures/social.app.json is the answer of GET /api/app at the baseline:
    // the mock answers the route with it. Rewritten as the tenants are.
    [Fact]
    public async Task TheMocksApp_IsTheAnswerOfScorpioSlack()
    {
        await using var host = await SocialHost.StartAsync();

        var problem = await MockFixtures.VerifyAppAsync(host, SocialHost.App);

        problem.ShouldBeNull();
    }
}
