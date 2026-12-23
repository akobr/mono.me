using _42.Platform.UI.Admin.Automation.Pages;
using _42.Testing.UI.Automation.Runtime.TUnit;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace _42.Platform.UI.Admin.AutomationTests.Checks;

// The credentials that the admin UI shows once are secrets of the test before any check can fail with them in its
// message (OneTimeSecretDialog.WaitForAsync): the real page objects against a stand-in of the dialogs with the markup of
// OneTimeSecretDialog.vue and made-up credentials, in a headless Chromium, also when the dialog is not as they expect it.
// Skipped when Playwright's Chromium is not installed (pwsh bin/<configuration>/net10.0/playwright.ps1 install
// --only-shell chromium), except on a build server (the variable CI is true), where it fails, so that no job loses these
// checks without a word.
[Category(PlatformCategories.ChromiumChecks)]
[Unreported]
public sealed class OneTimeSecretDialogTests
{
    private const string Id = "0b5e1c52-6f0f-4a5e-9d0c-3f1f3b6f7a10";
    private const string ApiKey = "sample-key.0123456789abcdef";
    private const string CertificatePassword = "sample-password-0123456789";

    private static readonly AppRoutes Routes = new("acme", "billing", AppRoutes.DefaultView);

    // What the page objects registered, as Scope.AddSecret gets it.
    private readonly List<string> secrets = [];

    [Test]
    public async Task ANewMachine_HasItsKeyRegistered_AndNotItsId()
    {
        await using var browser = await OpenAsync(Dialog(OneTimeSecretDialog.CreatedTitle, Credentials("API key", ApiKey)));

        var dialog = await NewMachine(browser).CreateAsync();

        await Assert.That(secrets).IsEquivalentTo(new[] { ApiKey });
        await Assert.That(await dialog.IdAsync()).IsEqualTo(Id);
        await Assert.That(await dialog.ApiKeyAsync()).IsEqualTo(ApiKey);
        await dialog.AcknowledgeAsync();
    }

    [Test]
    public async Task ASharedCertificate_HasItsPasswordRegistered()
    {
        await using var browser = await OpenAsync(Dialog(OneTimeSecretDialog.IssuedTitle, Credentials("Certificate password", CertificatePassword)));

        await new IssueCertificateDialog(App(browser)).IssueAsync();

        await Assert.That(secrets).IsEquivalentTo(new[] { CertificatePassword });
    }

    // The check of the id fails with the snapshot of the whole page.
    [Test]
    public async Task WithARenamedId_TheCheckThatFails_ShowsNoKey()
    {
        await using var browser = await OpenAsync(Dialog(OneTimeSecretDialog.CreatedTitle, Credentials("API key", ApiKey), idLabel: "Identifier"));
        var dialog = await NewMachine(browser).CreateAsync();

        var failure = await FailureOfAsync(dialog.IdAsync);

        await Assert.That(failure).IsTypeOf<PlaywrightException>();
        await ExpectNoCredentialAsync(failure);
    }

    // The check that the dialog closed fails with the snapshot of the dialog.
    [Test]
    public async Task ADialogThatDoesNotClose_TheCheckThatFails_ShowsNoKey()
    {
        await using var browser = await OpenAsync(Dialog(OneTimeSecretDialog.CreatedTitle, Credentials("API key", ApiKey) + Credentials("Certificate password", CertificatePassword), closes: false));
        var dialog = await NewMachine(browser).CreateAsync();

        var failure = await FailureOfAsync(dialog.AcknowledgeAsync);

        await Assert.That(failure).IsTypeOf<PlaywrightException>();
        await ExpectNoCredentialAsync(failure);
    }

    // The page object does not find the dialog: its own wait shows no snapshot, and the credentials on the page are
    // registered for whatever reads the page next.
    [Test]
    public async Task WithAnotherTitle_TheWaitFails_WithoutTheKey_AndRegistersIt()
    {
        await using var browser = await OpenAsync(Dialog("Machine credentials", Credentials("API key", ApiKey)));

        var failure = await FailureOfAsync(NewMachine(browser).CreateAsync);

        await Assert.That(failure).IsTypeOf<TimeoutException>();
        await Assert.That(failure.ToString()).DoesNotContain(ApiKey);
        await Assert.That(secrets).Contains(ApiKey);
        await ExpectNoCredentialAsync(await FailureOfAsync(() => Expect(browser.Page.GetByText("No such text")).ToBeVisibleAsync(new() { Timeout = 500 })));
    }

    // The credential is where the page object does not look for it: nothing is registered, so no check may follow.
    [Test]
    public async Task WithTheKeyInAnotherElement_TheDialogIsRefused_WithoutTheKey()
    {
        await using var browser = await OpenAsync(Dialog(OneTimeSecretDialog.CreatedTitle, Credentials("API key", ApiKey).Replace("code>", "span>", StringComparison.Ordinal)));

        var failure = await FailureOfAsync(NewMachine(browser).CreateAsync);

        await Assert.That(failure).IsTypeOf<InvalidOperationException>();
        await Assert.That(failure.ToString()).DoesNotContain(ApiKey);
        await Assert.That(secrets).IsEmpty();
    }

    // A page object whose App cannot register a secret stops before a check can print it.
    [Test]
    public async Task WithoutAddSecret_TheDialogIsRefused()
    {
        await using var browser = await OpenAsync(Dialog(OneTimeSecretDialog.CreatedTitle, Credentials("API key", ApiKey)));
        var app = new App(browser.Page, apiWriteTimeoutMs: 2_000);

        var failure = await FailureOfAsync(new MachineCreateDialog(app, Routes).CreateAsync);

        await Assert.That(failure).IsTypeOf<InvalidOperationException>();
        await Assert.That(failure.ToString()).DoesNotContain(ApiKey);
    }

    // The dialogs "New machine access" and "Issue a shared certificate"; Create and Issue close theirs and show the
    // credentials.
    private static string Dialog(string title, string credentials, string idLabel = "Id", bool closes = true)
    {
        return $$"""
            <!doctype html>
            <html><body>
            <div role="dialog" aria-label="New machine access"><button onclick="show()">Create</button></div>
            <div role="dialog" aria-label="Issue a shared certificate"><button onclick="show()">Issue</button></div>
            <template>
              <div role="dialog" aria-labelledby="title" id="credentials">
                <h2 id="title" data-slot="title">{{title}}</h2>
                <p data-slot="description">{{OneTimeSecretDialog.DescriptionText}}</p>
                <div><span>{{idLabel}}</span> <code>{{Id}}</code></div>
                {{credentials}}
                <label><input type="checkbox" onclick="document.getElementById('done').disabled = !this.checked">I have stored these credentials</label>
                <button id="done" disabled onclick="{{(closes ? "document.getElementById('credentials').remove()" : string.Empty)}}">Done</button>
              </div>
            </template>
            <script>
              function show() {
                const credentials = document.querySelector('template').content.cloneNode(true);
                document.querySelectorAll('[role=dialog]').forEach(dialog => dialog.remove());
                document.body.append(credentials);
              }
            </script>
            </body></html>
            """;
    }

    // A form field of the dialog: its label, the credential and its Copy button.
    private static string Credentials(string label, string value)
    {
        return $"""<div data-slot="root"><label data-slot="label">{label}</label><div><code>{value}</code><button>Copy</button></div></div>""";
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

        throw new InvalidOperationException("The page object did not fail.");
    }

    private static async Task<StandInPage> OpenAsync(string html)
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

    private static bool IsNotInstalled(PlaywrightException exception)
    {
        return exception.Message.Contains("Executable doesn't exist", StringComparison.Ordinal);
    }

    private static bool IsBuildServer()
    {
        return string.Equals(Environment.GetEnvironmentVariable("CI"), "true", StringComparison.OrdinalIgnoreCase);
    }

    private App App(StandInPage browser)
    {
        return new App(browser.Page, apiWriteTimeoutMs: 2_000, addSecret: secrets.Add);
    }

    private MachineCreateDialog NewMachine(StandInPage browser)
    {
        return new MachineCreateDialog(App(browser), Routes);
    }

    // The text of a failure as the test reports it (TestScope.Redact), without a credential.
    private async Task ExpectNoCredentialAsync(Exception failure)
    {
        var shown = secrets.Aggregate(failure.ToString(), (text, secret) => text.Replace(secret, "***", StringComparison.Ordinal));
        await Assert.That(shown).DoesNotContain(ApiKey);
        await Assert.That(shown).DoesNotContain(CertificatePassword);
        await Assert.That(shown).Contains("***").Because("Playwright adds the snapshot of the page to the message, which is why the credentials are registered first");
    }

    private sealed class StandInPage(IPlaywright playwright, IPage page) : IAsyncDisposable
    {
        public IPage Page => page;

        public async ValueTask DisposeAsync()
        {
            await page.Context.Browser!.CloseAsync();
            playwright.Dispose();
        }
    }
}
