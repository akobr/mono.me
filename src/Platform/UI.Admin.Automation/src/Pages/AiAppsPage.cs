using System.Text.RegularExpressions;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace _42.Platform.UI.Admin.Automation.Pages;

// /account/ai-apps (pages/account.ai-apps.vue, 424-335), where a person lets an AI app write for them in one project
// until a time they choose. A page without the shell (no sidebar and no user menu), one card in one of its states:
// - the request behind a code (?code=482-915-037, the link an app shows): the question "Let an app write in
//   <org>.<project>?", a list with the App (its client id, plain text and never a link, since an app names itself), the
//   Project with the person's role, and the Code to compare with the one in the conversation; the durations "How long may
//   it write?" (1 hour, 8 hours, 1 day, 7 days; 1 day at first) with the end in words; what the app may and may not do;
//   "Don't allow", which sends nothing, and "Allow". Allow needs a recent sign-in (StepUpDialog), toasts "The app may
//   write in <project>" and replaces the page with /account, so Back does not return to the code;
// - an alert instead of the durations and Allow when the person's role is too low ("You need the Contributor role in
//   <project>") or the request ended, and an alert above the buttons when the API refused ("The app was not allowed to
//   write" with the API's text);
// - the field "Code" with "Continue" while there is no request: without a code in the address, or with one that finds
//   nothing (the alert "No request waits with this code" with the signed-in account and "Sign out").
// The card of the apps that may write is on the Account page (AccountPage.AiAppsCard).
public sealed partial class AiAppsPage(App app, AppRoutes routes)
{
    // The role an app needs its person to have in the project.
    public const string RequiredRole = "Contributor";

    // The duration that is chosen when the page opens.
    public const string DefaultDuration = "1 day";

    public const string LettersError = "This code has only digits, such as 482-915-037. One with letters signs in a device, which gives full access.";

    public const string DigitsError = "The code has nine digits, such as 482-915-037.";

    public const string NoRequestTitle = "No request waits with this code";

    public const string RefusedTitle = "The app was not allowed to write";

    // The durations the page offers, in their order.
    public static readonly IReadOnlyList<string> Durations = ["1 hour", "8 hours", "1 day", "7 days"];

    // The page's heading while it asks for a code; the question (Question) replaces it once a request is found.
    public ILocator Heading => app.Page.GetByRole(AriaRole.Heading, new() { Name = "AI apps", Exact = true, Level = 1 });

    public ILocator CodeField => app.Page.GetByRole(AriaRole.Textbox, new() { Name = "Code", Exact = true });

    // Why what was typed is no code: LettersError or DigitsError.
    public ILocator CodeError => NuxtLocators.FieldError(Page, "Code");

    public ILocator ContinueButton => app.Page.GetByRole(AriaRole.Button, new() { Name = "Continue", Exact = true });

    // The alert of a code that finds nothing.
    public ILocator NoRequestAlert => NuxtLocators.Alert(Page, NoRequestTitle);

    // The client id of the app that asks.
    public ILocator ClientId => Detail("App").Locator("p").First;

    // The project "<org>.<project>" with the person's role in it ("Your role: Owner").
    public ILocator Project => Detail("Project");

    // The code of the request, as the app shows it: 482-915-037.
    public ILocator Code => Detail("Code").Locator("p").First;

    public ILocator DurationGroup => app.Page.GetByRole(AriaRole.Radiogroup, new() { Name = "How long may it write?", Exact = true });

    // "Until <date and time>. You can revoke it on your account page at any time."
    public ILocator End => app.Page.GetByText(EndText());

    public ILocator AllowButton => app.Page.GetByRole(AriaRole.Button, new() { Name = "Allow", Exact = true });

    public ILocator RefuseLink => app.Page.GetByRole(AriaRole.Link, new() { Name = "Don't allow", Exact = true });

    // The API's text of a refusal, under RefusedTitle.
    public ILocator RefusedDescription => NuxtLocators.AlertDescription(Page, RefusedTitle);

    private ILocator Page => app.Page.Locator(":root");

    // The toast of an app that was allowed.
    public static string AllowedText(string project)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(project);
        return $"The app may write in {project}";
    }

    // The question of the request, the page's heading.
    public ILocator Question(string project)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(project);
        return app.Page.GetByRole(AriaRole.Heading, new() { Name = $"Let an app write in {project}?", Exact = true, Level = 1 });
    }

    // The radio button of a duration (Durations); its label is what a pointer hits.
    public ILocator Duration(string duration)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(duration);
        return DurationGroup.GetByRole(AriaRole.Radio, new() { Name = duration, Exact = true });
    }

    // The alert of a person whose role is too low, in place of the durations and Allow.
    public ILocator RoleTooLowAlert(string project)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(project);
        return NuxtLocators.Alert(Page, $"You need the {RequiredRole} role in {project}");
    }

    // Opens the link an app shows, with its code, and waits for the question of the project's request.
    public async Task OpenRequestAsync(string code, string project)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);

        await app.GotoAsync(routes.AiApps(code));
        await Expect(Question(project)).ToBeVisibleAsync(new() { Timeout = app.ApiTimeoutMs });
    }

    // Opens the page without a code and waits for its field, which has the focus.
    public async Task OpenAsync()
    {
        await app.GotoAsync(routes.AiApps());
        await Expect(Heading).ToBeVisibleAsync();
        await Expect(CodeField).ToBeFocusedAsync();
    }

    // Types a code over the field's and sends it with Enter.
    public async Task EnterCodeAsync(string code)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);

        await CodeField.FillAsync(code);
        await CodeField.PressAsync("Enter");
    }

    // Chooses how long the app may write (one of Durations) and waits until it is the chosen one.
    public async Task ChooseDurationAsync(string duration)
    {
        await DurationGroup.GetByText(duration, new() { Exact = true }).ClickAsync();
        await Expect(Duration(duration)).ToBeCheckedAsync();
    }

    [GeneratedRegex(@"^Until .+\. You can revoke it on your account page at any time\.$")]
    private static partial Regex EndText();

    // A row of the request's list by its term: "App", "Project" or "Code".
    private ILocator Detail(string term)
    {
        return app.Page.Locator("dl > div")
            .Filter(new() { Has = app.Page.GetByRole(AriaRole.Term).Filter(new() { HasTextRegex = NuxtLocators.Exactly(term) }) })
            .GetByRole(AriaRole.Definition);
    }
}
