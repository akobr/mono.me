using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace _42.Platform.UI.Admin.Automation.Pages;

// The dialog "Confirm it's you" (components/shell/StepUpDialog.vue, 424-264), over any page: an operation needs a sign-in
// within the API's window (Auth:StepUp:MaxAge, 10 minutes by default) and the last one is older. "Sign in again" leaves
// for the sign-in and comes back to the same page with the toast "You signed in again"; nothing is repeated, so the
// person takes the action again. "Cancel" does nothing. On the mock MockApi.MakeSignInStaleAsync makes the sign-in stale,
// and the new sign-in returns at once.
public sealed partial class StepUpDialog(App app)
{
    public const string Title = "Confirm it's you";

    // The toast of the page after the new sign-in.
    public const string SignedInAgainText = "You signed in again";

    public ILocator Root => app.Page.GetByRole(AriaRole.Dialog, new() { Name = Title, Exact = true });

    public ILocator CancelButton => Root.GetByRole(AriaRole.Button, new() { Name = "Cancel", Exact = true });

    public ILocator SignInAgainButton => Root.GetByRole(AriaRole.Button, new() { Name = "Sign in again", Exact = true });

    public async Task CancelAsync()
    {
        await CancelButton.ClickAsync();
        await Expect(Root).ToBeHiddenAsync();
    }
}
