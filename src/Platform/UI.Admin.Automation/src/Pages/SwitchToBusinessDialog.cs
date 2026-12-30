using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace _42.Platform.UI.Admin.Automation.Pages;

// The confirmation of "Switch to business" on the Account page (424-357), a ConfirmDialog.vue opened by a private
// person: its description asks to read the Data Processing Agreement too, it lists the current Customer License
// Agreement and Data Processing Agreement with their links (each opening in a new tab) and version lines, says that
// only the operator changes a business back to a private person, and has "Cancel" and "Sign up as a business", which
// accepts both in the business capacity (path SwitchToBusiness): the dialog closes with the toast "You signed up as a
// business." and the Account page reads the account as a business. An acceptance that does not pass leaves it open with
// an alert ("Signing up as a business failed" with the API's message, or the new versions after they changed).
public sealed partial class SwitchToBusinessDialog(App app)
{
    public const string Title = "Switch to business";

    public const string DescriptionText = "A business customer accepts the Data Processing Agreement too. Read it, then sign up as a business.";

    public const string FinalText = "Only the operator of the platform can change a business account back to a private person.";

    public const string ConfirmLabel = "Sign up as a business";

    // The toast of a switch that passed.
    public const string DoneText = "You signed up as a business.";

    public ILocator Root => app.Page.GetByRole(AriaRole.Dialog, new() { Name = Title, Exact = true });

    // The description under the title (Nuxt UI's description slot).
    public ILocator Description => Root.Locator("[data-slot=\"description\"]");

    // The entries of the list of documents, in their order: each the document's link and its version line.
    public ILocator Documents => Root.GetByRole(AriaRole.Listitem);

    public ILocator FinalNote => Root.GetByText(FinalText, new() { Exact = true });

    public ILocator CancelButton => Root.GetByRole(AriaRole.Button, new() { Name = "Cancel", Exact = true });

    public ILocator ConfirmButton => Root.GetByRole(AriaRole.Button, new() { Name = ConfirmLabel, Exact = true });

    // Nuxt UI's close button in the header (the X).
    public ILocator CloseButton => Root.GetByRole(AriaRole.Button, new() { Name = "Close", Exact = true });

    // The alert of a switch that did not pass, above the buttons.
    public ILocator FailureAlert => Root.GetByRole(AriaRole.Alert).First;

    // A document's link by its name: "Customer License Agreement" or "Data Processing Agreement".
    public ILocator Document(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return Root.GetByRole(AriaRole.Link, new() { Name = name, Exact = true });
    }

    // The version line of a document by its name: "Version 0.1".
    public ILocator DocumentVersion(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        // The filter's locator is relative to the entry, so it starts from the page, not from the dialog.
        return Documents.Filter(new() { Has = app.Page.GetByRole(AriaRole.Link, new() { Name = name, Exact = true }) }).Locator("span");
    }

    // Clicks "Sign up as a business" and waits until the dialog closed: the API recorded the acceptance, a write, so the
    // wait takes up to Target:ApiWriteTimeoutMs; the dialog's alert throws with its text.
    public async Task ConfirmAsync()
    {
        await ConfirmButton.ClickAsync();

        // The dialog without an alert is gone once it closed, or once the alert shows.
        var waiting = Root.Filter(new() { HasNot = app.Page.GetByRole(AriaRole.Alert) });
        await Expect(waiting).ToBeHiddenAsync(new() { Timeout = app.ApiWriteTimeoutMs });
        if (await FailureAlert.IsVisibleAsync())
        {
            throw new PlaywrightException($"The switch to business did not pass: {await ErrorStates.TextAsync(FailureAlert)}");
        }
    }
}
