using _42.Platform.Exhibition.Apps.Shared.UnitTests.Support;

namespace _42.Platform.Exhibition.Apps.Hr.UnitTests;

// What the Director's catalog promises of HR, and the fixture of the SPA's mock: both come from the running
// application, so neither can part from it unnoticed.
public class CatalogTests
{
    public static TheoryData<string> Scenarios => new(CatalogEffects.ScenariosOf(HrHost.App));

    // For every effect of the scenario that names HR: the baseline values before the write, the expected ones after
    // it, the baseline again after the restore, and the tenants listed as unchanged stay as they were.
    [Theory]
    [MemberData(nameof(Scenarios))]
    public async Task Hr_ShowsWhatTheScenarioPromises(string scenario)
    {
        await using var host = await HrHost.StartAsync();

        var problems = await CatalogEffects.CheckAsync(host, HrHost.App, scenario);

        problems.ShouldBeEmpty();
    }

    [Fact]
    public void TheScenariosOfHr_AreTheseThree()
    {
        CatalogEffects.ScenariosOf(HrHost.App).ShouldBe(["more-leave", "nine-lives", "rebrand-acme"]);
    }

    // src/Platform/Exhibition/ui/src/app/mock/fixtures/hr.tenants.json is the answer of GET /api/tenants at the
    // baseline. When the application changes on purpose: EXHIBITION_WRITE_FIXTURES=1, build again, and commit the file.
    [Fact]
    public async Task TheMocksTenants_AreTheAnswerOfHr()
    {
        await using var host = await HrHost.StartAsync();

        var problem = await MockFixtures.VerifyTenantsAsync(host, HrHost.App);

        problem.ShouldBeNull();
    }

    // src/Platform/Exhibition/ui/src/app/mock/fixtures/hr.app.json is the answer of GET /api/app at the baseline:
    // the mock answers the route with it. Rewritten as the tenants are.
    [Fact]
    public async Task TheMocksApp_IsTheAnswerOfHr()
    {
        await using var host = await HrHost.StartAsync();

        var problem = await MockFixtures.VerifyAppAsync(host, HrHost.App);

        problem.ShouldBeNull();
    }
}
