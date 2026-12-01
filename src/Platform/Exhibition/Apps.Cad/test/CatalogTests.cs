using _42.Platform.Exhibition.Apps.Shared.UnitTests.Support;

namespace _42.Platform.Exhibition.Apps.Cad.UnitTests;

// What the Director's catalog promises of LooneyCAD, and the fixture of the SPA's mock: both come from the running
// application, so neither can part from it unnoticed.
public class CatalogTests
{
    public static TheoryData<string> Scenarios => new(CatalogEffects.ScenariosOf(CadHost.App));

    // For every effect of the scenario that names cad: the baseline values before the write, the expected ones after
    // it, and the baseline again after the restore.
    [Theory]
    [MemberData(nameof(Scenarios))]
    public async Task LooneyCad_ShowsWhatTheScenarioPromises(string scenario)
    {
        await using var host = await CadHost.StartAsync();

        var problems = await CatalogEffects.CheckAsync(host, CadHost.App, scenario);

        problems.ShouldBeEmpty();
    }

    [Fact]
    public void TheScenariosOfLooneyCad_AreTheseThree()
    {
        CatalogEffects.ScenariosOf(CadHost.App).ShouldBe(["gravity-on", "hang-time", "rebrand-acme"]);
    }

    // src/Platform/Exhibition/ui/src/app/mock/fixtures/cad.tenants.json is the answer of GET /api/tenants at the
    // baseline. When the application changes on purpose: EXHIBITION_WRITE_FIXTURES=1, build again, and commit the file.
    [Fact]
    public async Task TheMocksTenants_AreTheAnswerOfLooneyCad()
    {
        await using var host = await CadHost.StartAsync();

        var problem = await MockFixtures.VerifyTenantsAsync(host, CadHost.App);

        problem.ShouldBeNull();
    }

    // src/Platform/Exhibition/ui/src/app/mock/fixtures/cad.app.json is the answer of GET /api/app at the baseline:
    // the mock answers the route with it. Rewritten as the tenants are.
    [Fact]
    public async Task TheMocksApp_IsTheAnswerOfLooneyCad()
    {
        await using var host = await CadHost.StartAsync();

        var problem = await MockFixtures.VerifyAppAsync(host, CadHost.App);

        problem.ShouldBeNull();
    }
}
