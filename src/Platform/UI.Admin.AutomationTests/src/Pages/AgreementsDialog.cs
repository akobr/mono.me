using System.Text.RegularExpressions;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace _42.Platform.UI.Admin.AutomationTests.Pages;

// The one-time question of the agreements (424-279): a modal over the shell of any page, for an account that has not
// accepted the current versions of its capacity (424-357): the Customer License Agreement and the Data Processing
// Agreement for a business, the CLA alone for a private person. An account that accepted nothing (created before the
// record, or through an invitation, as the pool users from DbCreator) is a business. "Accept the agreements" asks an
// account that accepted nothing, "Our agreements changed" one that accepted earlier versions. It lists the documents
// with their links and versions (for a private person the Privacy Policy as a link without a version) and can't be
// dismissed: no Close, and Escape does nothing; "Accept and continue" or "Sign out". The app loads the account
// and the agreements before its first page renders, so the question shows together with the shell. While it is open
// the rest of the page is aria-hidden: the user menu is not found by its role until it closes.
public sealed partial class AgreementsDialog(App app)
{
    public const string FirstTitle = "Accept the agreements";

    public const string ChangedTitle = "Our agreements changed";

    // The question by either title.
    public ILocator Root => app.Page.GetByRole(AriaRole.Dialog, new() { NameRegex = TitleName() });

    public ILocator AcceptButton => Root.GetByRole(AriaRole.Button, new() { Name = "Accept and continue", Exact = true });

    public ILocator SignOutButton => Root.GetByRole(AriaRole.Button, new() { Name = "Sign out", Exact = true });

    // The alert of an acceptance that did not pass, above the buttons: "Accepting the agreements failed" with the API's
    // message, or "The agreements changed again while this question was open" with the new versions in the list.
    public ILocator FailureAlert => Root.GetByRole(AriaRole.Alert).First;

    // A document's link by its name: "Customer License Agreement", "Data Processing Agreement" or "Privacy Policy".
    public ILocator Document(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return Root.GetByRole(AriaRole.Link, new() { Name = name, Exact = true });
    }

    // Accepts the versions it shows and waits until it closed: the API recorded the acceptance on the account, so the
    // question does not come back for these versions, in this session or a later one. The acceptance is a write (the
    // account and a notice per organization the account owns), so the wait takes up to Target:ApiWriteTimeoutMs; the
    // dialog's alert throws with its text.
    public async Task AcceptAsync()
    {
        await AcceptButton.ClickAsync();

        // The dialog without an alert is gone once it closed, or once the alert shows.
        var waiting = Root.Filter(new() { HasNot = app.Page.GetByRole(AriaRole.Alert) });
        await Expect(waiting).ToBeHiddenAsync(new() { Timeout = app.ApiWriteTimeoutMs });
        if (await FailureAlert.IsVisibleAsync())
        {
            throw new PlaywrightException($"The agreements were not accepted: {await ErrorStates.TextAsync(FailureAlert)}");
        }
    }

    [GeneratedRegex($"^({FirstTitle}|{ChangedTitle})$")]
    private static partial Regex TitleName();
}
