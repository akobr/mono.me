using Microsoft.Playwright;
using TUnit.Core;

namespace _42.Platform.UI.Admin.AutomationTests.Checks;

// A page of a headless Chromium with made-up markup of the admin UI, for the checks of the page objects (the category
// ChromiumChecks). Skips the check when Playwright's Chromium is not installed (pwsh bin/<configuration>/net10.0/
// playwright.ps1 install --only-shell chromium), except on a build server (the variable CI is true), where it fails, so
// that no job loses these checks without a word.
internal sealed class StandInPage : IAsyncDisposable
{
    private readonly IPlaywright playwright;

    private StandInPage(IPlaywright playwright, IPage page)
    {
        this.playwright = playwright;
        Page = page;
    }

    public IPage Page { get; }

    public static async Task<StandInPage> OpenAsync(string html)
    {
        var playwright = await Playwright.CreateAsync();
        try
        {
            var browser = await playwright.Chromium.LaunchAsync(new() { Headless = true });
            var page = await browser.NewPageAsync();
            await page.SetContentAsync(html);
            return new StandInPage(playwright, page);
        }
        catch (PlaywrightException exception)
        {
            playwright.Dispose();
            Skip.When(
                IsNotInstalled(exception) && !IsBuildServer(),
                $"Playwright's Chromium is not installed ({exception.Message.Split('\n')[0]}); pwsh bin/<configuration>/net10.0/playwright.ps1 install --only-shell chromium.");
            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        await Page.Context.Browser!.CloseAsync();
        playwright.Dispose();
    }

    private static bool IsNotInstalled(PlaywrightException exception)
    {
        return exception.Message.Contains("Executable doesn't exist", StringComparison.Ordinal);
    }

    private static bool IsBuildServer()
    {
        return string.Equals(Environment.GetEnvironmentVariable("CI"), "true", StringComparison.OrdinalIgnoreCase);
    }
}
