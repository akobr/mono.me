using _42.Platform.UI.Admin.Automation.Pages;
using _42.Testing.UI.Automation.Runtime.TUnit;

namespace _42.Platform.UI.Admin.AutomationTests.Checks;

// The one check of the invitation's token that only a deployed target can make: which token Continue of the landing gives
// AuthKit. The mock asks no AuthKit, so a run on it never comes here. The real page object against a stand-in of the
// landing and of AuthKit, in a headless Chromium (StandInPage).
[Category(PlatformCategories.ChromiumChecks)]
[ParallelLimiter<StandInPageLimit>]
[Unreported]
public sealed class InvitationLandingPageTests
{
    private const string Authorize = "https://auth.test/user_management/authorize?provider=authkit&state=s%26t";

    [Test]
    [Arguments(Authorize + "&invitation_token=tok%2Btest", "tok+test")]
    [Arguments(Authorize, null)]
    public async Task ContinueToAuthKit_ReturnsTheTokenOfTheAuthorizationRequest(string address, string? token)
    {
        await using var browser = await StandInPage.OpenAsync($"""
            <!doctype html>
            <button onclick="fetch('https://api.test/v1/auth/configuration').then(() => location.assign('{address}'))">Continue</button>
            """);
        browser.Page.SetDefaultTimeout(5_000);
        await browser.Page.RouteAsync("**/*", route => route.FulfillAsync(new()
        {
            ContentType = "text/html",
            Headers = new Dictionary<string, string> { ["Access-Control-Allow-Origin"] = "*" },
            Body = "<!doctype html>",
        }));

        var landing = new InvitationLandingPage(new App(browser.Page), AppRoutes.Parse("acme/billing"));

        await Assert.That(await landing.ContinueToAuthKitAsync()).IsEqualTo(token);
    }
}
