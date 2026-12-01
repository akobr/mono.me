using _42.Platform.Exhibition.Apps.Shared.UnitTests.Support;

namespace _42.Platform.Exhibition.Apps.Crm.UnitTests;

// What the Director's catalog promises of the CRM, and the fixture of the SPA's mock: both come from the running
// application, so neither can part from it unnoticed.
public class CatalogTests
{
    public static TheoryData<string> Scenarios => new(CatalogEffects.ScenariosOf(CrmHost.App));

    // For every effect of the scenario that names the CRM: the baseline values before the write, the expected ones
    // after it, the baseline again after the restore, and the tenants listed as unchanged stay as they were.
    [Theory]
    [MemberData(nameof(Scenarios))]
    public async Task TheCrm_ShowsWhatTheScenarioPromises(string scenario)
    {
        await using var host = await CrmHost.StartAsync();

        var problems = await CatalogEffects.CheckAsync(host, CrmHost.App, scenario);

        problems.ShouldBeEmpty();
    }

    [Fact]
    public void TheScenariosOfTheCrm_AreTheseFour()
    {
        CatalogEffects.ScenariosOf(CrmHost.App).ShouldBe(["contract-over", "kaboom", "rebrand-acme", "slow-skates"]);
    }

    // src/Platform/Exhibition/ui/src/app/mock/fixtures/crm.tenants.json is the answer of GET /api/tenants at the
    // baseline. When the application changes on purpose: EXHIBITION_WRITE_FIXTURES=1, build again, and commit the file.
    [Fact]
    public async Task TheMocksTenants_AreTheAnswerOfTheCrm()
    {
        await using var host = await CrmHost.StartAsync();

        var problem = await MockFixtures.VerifyTenantsAsync(host, CrmHost.App);

        problem.ShouldBeNull();
    }

    // src/Platform/Exhibition/ui/src/app/mock/fixtures/crm.app.json is the answer of GET /api/app at the baseline:
    // the mock answers the route with it. Rewritten as the tenants are.
    [Fact]
    public async Task TheMocksApp_IsTheAnswerOfTheCrm()
    {
        await using var host = await CrmHost.StartAsync();

        var problem = await MockFixtures.VerifyAppAsync(host, CrmHost.App);

        problem.ShouldBeNull();
    }
}
