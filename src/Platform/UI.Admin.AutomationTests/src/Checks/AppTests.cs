using _42.Platform.UI.Admin.Automation.Pages;
using _42.Testing.UI.Automation.Runtime.TUnit;
using Microsoft.Playwright;

namespace _42.Platform.UI.Admin.AutomationTests.Checks;

// The checks of the page object App that a test cannot see fail: no toast is shown (a check that passes also for a wrong
// toast tests nothing), and the query of the URL. The real page object against a stand-in of the toaster and of an address,
// in a headless Chromium (StandInPage).
[Category(PlatformCategories.ChromiumChecks)]
[ParallelLimiter<StandInPageLimit>]
[Unreported]
public sealed class AppTests
{
    private const string Address = "http://admin.test/";

    // The toaster as reka-ui renders it: the region is always there, a toast is an item of its list.
    private const string Toaster = """
        <!doctype html>
        <html><body>
        <div role="region" aria-label="Notifications (F8)"><ol></ol></div>
        <script>
          function toast(title, time) {
            const item = document.createElement('li');
            item.innerHTML = `<div data-slot="title">${title}</div>`;
            document.querySelector('ol').append(item);
            if (time) setTimeout(() => item.remove(), time);
          }
        </script>
        </body></html>
        """;

    // Shows the toast 400 ms after the watch of the toaster began (its MutationObserver), not after the page loaded: on a
    // busy computer the toast would be gone before the watch.
    private const string ToastDuringTheWatch = """
        time => {
          const observe = MutationObserver.prototype.observe;
          MutationObserver.prototype.observe = function (...args) {
            observe.apply(this, args);
            setTimeout(() => toast('Machine policy saved', time), 400);
          };
        }
        """;

    [Test]
    public async Task NoToast_Passes_WhenNoneIsShown()
    {
        await using var browser = await StandInPage.OpenAsync(Toaster);

        await AppOf(browser).ExpectNoToastAsync();
    }

    [Test]
    public async Task NoToast_Fails_ForAToastOnScreen()
    {
        await using var browser = await StandInPage.OpenAsync(Toaster);
        await browser.Page.EvaluateAsync("toast('Machine policy saved')");

        await Assert.That(await FailureOfAsync(AppOf(browser).ExpectNoToastAsync)).IsAssignableTo<PlaywrightException>();
    }

    // A toast of a wrong outcome may come a little after the outcome itself, and it may be gone again by the end.
    [Test]
    [Arguments(0)]
    [Arguments(100)]
    public async Task NoToast_Fails_ForAToastThatComesLater(int time)
    {
        await using var browser = await StandInPage.OpenAsync(Toaster);
        await browser.Page.EvaluateAsync(ToastDuringTheWatch, time);

        var failure = await FailureOfAsync(AppOf(browser).ExpectNoToastAsync);

        await Assert.That(failure.Message).IsEqualTo("No toast was expected, but one was shown: 'Machine policy saved'.");
    }

    [Test]
    public async Task ToastsGone_WaitsForTheToastOfAnEarlierStep()
    {
        await using var browser = await StandInPage.OpenAsync(Toaster);
        await browser.Page.EvaluateAsync("toast('Machine policy saved', 1500)");
        var app = AppOf(browser);

        await app.ExpectToastsGoneAsync();
        await app.ExpectNoToastAsync();
    }

    [Test]
    [Arguments("?q=type%3Arst+spike", "type:rst spike")]
    [Arguments("?q=type:rst%20spike", "type:rst spike")]
    [Arguments("?mock-scenario=showcase&q=key:exe.*.payments.*&depth=2", "key:exe.*.payments.*")]
    [Arguments("?depth=2&q=#graph", "")]
    [Arguments("?q", "")]
    [Arguments("?depth=2", null)]
    [Arguments("", null)]
    [Arguments("?faq=rst#q=rst", null)]
    public async Task Query_Passes_ForTheValueOfTheParameter(string query, string? value)
    {
        await using var browser = await OpenAddressAsync(query);

        await AppOf(browser).ExpectQueryAsync("q", value);
    }

    [Test]
    [Arguments("?q=rst.spikes", "rst.spike", "'rst.spike'")]
    [Arguments("?faq=rst", "rst", "'rst'")]
    [Arguments("?q=rst", null, "absent")]
    [Arguments("", "", "''")]
    public async Task Query_Fails_ForAnotherValue(string query, string? value, string expected)
    {
        await using var browser = await OpenAddressAsync(query);

        var failure = await FailureOfAsync(() => AppOf(browser).ExpectQueryAsync("q", value));

        await Assert.That(failure.Message).IsEqualTo($"The query parameter q of the URL did not become {expected}; the page is at {Address}{query}.");
    }

    // Nothing asks a server: the page object reads the address only.
    private static async Task<StandInPage> OpenAddressAsync(string query)
    {
        var browser = await StandInPage.OpenAsync(string.Empty);
        await browser.Page.RouteAsync($"{Address}**", route => route.FulfillAsync(new() { ContentType = "text/html", Body = "<!doctype html>" }));
        await browser.Page.GotoAsync(Address + query);
        return browser;
    }

    private static App AppOf(StandInPage browser)
    {
        browser.Page.SetDefaultTimeout(2_000);
        return new App(browser.Page);
    }

    private static async Task<Exception> FailureOfAsync(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception exception)
        {
            return exception;
        }

        throw new InvalidOperationException("The check did not fail.");
    }
}
