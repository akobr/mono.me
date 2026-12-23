using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace _42.Platform.UI.Admin.Automation.Pages;

// The credentials the API shows once (OneTimeSecretDialog.vue): "Machine access created" after New machine, "New
// credentials" after a reset, "Shared certificate issued" after Issue certificate. "These credentials are shown only
// once. Store them now.", the warning "Shown only once" with what closing discards, the "Id" (a machine id or a
// shared certificate's thumbprint, in a code element), the "API key" with "Copy", "Download .pfx" (<id>.pfx or
// <label>.pfx) and the "Certificate password" for a certificate of its own, the info "Uses a shared certificate" for a
// machine on a shared certificate, and "Ready-to-paste snippets" (curl and .env) with an API key. It cannot be
// dismissed: Escape and a click outside do nothing and it has no close button; "Done" is enabled once "I have stored
// these credentials" is checked. A secret Copy toasts "The clipboard contains a secret".
// The message of a failed Expect holds the ARIA snapshot of the element, or of the whole page when the element is
// missing, so while this dialog is open it holds the credentials. WaitForAsync is therefore the only way to get the
// dialog: it registers them as secrets of the test before any check can fail.
public sealed partial class OneTimeSecretDialog
{
    public const string CreatedTitle = "Machine access created";
    public const string ResetTitle = "New credentials";
    public const string IssuedTitle = "Shared certificate issued";
    public const string DescriptionText = "These credentials are shown only once. Store them now.";

    private readonly App app;
    private readonly string title;

    private OneTimeSecretDialog(App app, string title)
    {
        this.app = app;
        this.title = title;
    }

    public ILocator Root => app.Page.GetByRole(AriaRole.Dialog, new() { Name = title, Exact = true });

    public ILocator ShownOnlyOnce => NuxtLocators.Alert(Root, "Shown only once");

    // What closing the dialog discards, the description of ShownOnlyOnce.
    public ILocator DiscardHint => NuxtLocators.AlertDescription(Root, "Shown only once");

    // The id after "Id": the machine id, or a shared certificate's thumbprint.
    public ILocator Id => Root.GetByText("Id", new() { Exact = true }).Locator("xpath=following-sibling::code[1]");

    public ILocator ApiKeyField => NuxtLocators.Field(Root, "API key");

    public ILocator ApiKey => ApiKeyField.Locator("code");

    public ILocator CopyApiKeyButton => ApiKeyField.GetByRole(AriaRole.Button, new() { Name = "Copy", Exact = true });

    public ILocator DownloadPfxButton => Root.GetByRole(AriaRole.Button, new() { Name = "Download .pfx", Exact = true });

    public ILocator CertificatePasswordField => NuxtLocators.Field(Root, "Certificate password");

    public ILocator SharedCertificateAlert => NuxtLocators.Alert(Root, "Uses a shared certificate");

    public ILocator SnippetsSummary => Root.GetByText("Ready-to-paste snippets", new() { Exact = true });

    public ILocator StoredCheckbox => Root.GetByRole(AriaRole.Checkbox, new() { Name = "I have stored these credentials", Exact = true });

    public ILocator DoneButton => Root.GetByRole(AriaRole.Button, new() { Name = "Done", Exact = true });

    // Nuxt UI's close button, which this dialog does not have.
    public ILocator CloseButton => Root.GetByRole(AriaRole.Button, new() { Name = "Close", Exact = true });

    // Waits until the dialog of the title shows its credentials, as the answer to a write (Target:ApiWriteTimeoutMs), and
    // registers them as secrets of the test (App.AddSecret). Waits only with WaitForAsync, whose message has no snapshot.
    // When the dialog does not show, the credentials of whatever dialog is open instead are registered too, for the
    // checks, the reports and the output model that still read the page. A dialog without a credential to register is
    // refused, because the credential is then in a place this page object does not know.
    public static async Task<OneTimeSecretDialog> WaitForAsync(App app, string title)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentException.ThrowIfNullOrWhiteSpace(title);

        var dialog = new OneTimeSecretDialog(app, title);
        try
        {
            await dialog.Root.WaitForAsync(new() { Timeout = app.ApiWriteTimeoutMs });
            await dialog.Root.Locator("code").First.WaitForAsync();
        }
        catch (TimeoutException)
        {
            await dialog.RegisterSecretsAsync(app.Page.GetByRole(AriaRole.Dialog));
            throw;
        }

        if (await dialog.RegisterSecretsAsync(dialog.Root) == 0)
        {
            throw new InvalidOperationException($"The dialog '{title}' shows no credential in a code element, so none is registered as a secret and a failed check would print it: update {nameof(OneTimeSecretDialog)} to the dialog's markup.");
        }

        return dialog;
    }

    // The code of a snippet of the open "Ready-to-paste snippets": "curl" or ".env".
    public ILocator Snippet(string label)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        return Root.Locator("details > div").Filter(new() { Has = app.Page.GetByText(label, new() { Exact = true }) }).Locator("pre");
    }

    public async Task<string> IdAsync()
    {
        await Expect(Id).ToBeVisibleAsync();
        return (await Id.InnerTextAsync()).Trim();
    }

    public async Task<string> ApiKeyAsync()
    {
        await Expect(ApiKey).ToBeVisibleAsync();
        return (await ApiKey.InnerTextAsync()).Trim();
    }

    // Checks "I have stored these credentials", clicks Done and waits until the dialog closed.
    public async Task AcknowledgeAsync()
    {
        await StoredCheckbox.CheckAsync();
        await DoneButton.ClickAsync();
        await Expect(Root).ToBeHiddenAsync();
    }

    // Everything the dialog has in a code element but the id: the API key, the certificate password, and whatever it may
    // show there next. By the element and not by the label, so a renamed label hides more and never less; the snippets
    // hold the same key. Returns how many it registered.
    private async Task<int> RegisterSecretsAsync(ILocator scope)
    {
        var registered = 0;
        var id = await Id.CountAsync() == 1 ? await Id.InnerTextAsync() : null;
        foreach (var text in await scope.Locator("code").AllInnerTextsAsync())
        {
            if (!string.IsNullOrWhiteSpace(text) && !string.Equals(text, id, StringComparison.Ordinal))
            {
                app.AddSecret(text.Trim());
                registered++;
            }
        }

        return registered;
    }
}
