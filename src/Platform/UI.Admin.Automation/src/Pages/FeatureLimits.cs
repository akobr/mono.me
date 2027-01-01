using System.Text.RegularExpressions;
using Microsoft.Playwright;
using TUnit.Core;
using static Microsoft.Playwright.Assertions;

namespace _42.Platform.UI.Admin.Automation.Pages;

// What a project can't have (424-458): a credential kind or a secret level that the deployment doesn't offer, or that
// the plan of the organization doesn't include. The page disables its control and says why next to it, as the control's
// accessible description. It reads the reasons in the background and leaves the control enabled until then, so a quick
// test may still turn it on, and the API refuses the save. A deployment can also leave out what it doesn't offer, with no
// control and no reason (Clients:AdminUi:ShowNotOffered, 424-607). A test that needs the kind or the level is skipped with
// the reason either way; it never fails for it.
internal static partial class FeatureLimits
{
    // The text of the elements that describe the control (aria-describedby).
    private const string DescriptionScript = """
        element => (element.getAttribute('aria-describedby') ?? '').split(/\s+/)
          .map(id => id && document.getElementById(id)?.textContent.trim()).filter(Boolean).join(' ')
        """;

    // Skips the test when a card that has loaded leaves the control out, because the deployment doesn't offer what it is for.
    // controls are all controls of its kind in the card, and known are those of them with a name that the page objects know:
    // a card with a control of another name has renamed one, so nothing is taken for left out and the test that looks for
    // it fails. A control that is gone by mistake looks the same as one that is left out.
    public static async Task SkipWhenLeftOutAsync(ILocator control, ILocator controls, ILocator known, ILocator loaded, string what)
    {
        if (await IsLeftOutAsync(control, controls, known, loaded))
        {
            Skip.Test($"The test needs {what}. The settings leave it out, so this deployment doesn't offer it.");
        }
    }

    public static async Task<bool> IsLeftOutAsync(ILocator control, ILocator controls, ILocator known, ILocator loaded)
    {
        ArgumentNullException.ThrowIfNull(control);
        ArgumentNullException.ThrowIfNull(controls);
        ArgumentNullException.ThrowIfNull(known);
        ArgumentNullException.ThrowIfNull(loaded);

        await Expect(loaded).ToBeVisibleAsync();
        return await control.CountAsync() == 0 && await controls.CountAsync() == await known.CountAsync();
    }

    // Turns the checkbox or the switch on, once the page shows it; what names what the test needs from it.
    public static async Task TurnOnAsync(ILocator control, string what)
    {
        ArgumentNullException.ThrowIfNull(control);

        SkipWhenLimited(what, await control.EvaluateAsync<string>(DescriptionScript));
        try
        {
            await control.SetCheckedAsync(true);
        }
        catch (TimeoutException)
        {
            // The reason may have come between the look and the click, which then waited for an enabled control.
            SkipWhenLimited(what, await control.EvaluateAsync<string>(DescriptionScript));
            throw;
        }
    }

    // Skips the test when the text next to a control says that the deployment or the plan keeps it from the project.
    public static void SkipWhenLimited(string what, string? reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(what);

        if (reason is not null && Reason().IsMatch(reason))
        {
            Skip.Test($"The test needs {what}. {reason.Trim()}");
        }
    }

    // Skips the test when the API refused for the same reason, by its message.
    public static void SkipWhenRefused(string message)
    {
        ArgumentNullException.ThrowIfNull(message);

        if (Refusal().IsMatch(message))
        {
            Skip.Test(message.Trim());
        }
    }

    // Waits until done shows (the toast of a save, the dialog that follows it) or the page shows the API's refusal, which
    // skips the test (SkipWhenRefused) or fails it at once with its text. It ends with done alone: the wait for either
    // proves neither.
    public static async Task ExpectDoneAsync(ILocator done, ILocator refusal, string what)
    {
        ArgumentNullException.ThrowIfNull(done);
        ArgumentNullException.ThrowIfNull(refusal);

        await Expect(done.Or(refusal).First).ToBeVisibleAsync();
        if (!await done.IsVisibleAsync())
        {
            await FailRefusedAsync(refusal, what);
        }

        await Expect(done).ToBeVisibleAsync();
    }

    // Skips the test with the refusal that the page shows (SkipWhenRefused), or fails it with its text.
    public static async Task FailRefusedAsync(ILocator refusal, string what)
    {
        ArgumentNullException.ThrowIfNull(refusal);

        var message = await refusal.InnerTextAsync();
        SkipWhenRefused(message);
        throw new InvalidOperationException($"{what} was refused: {message.Trim()}");
    }

    // "This deployment doesn't offer it.", "This deployment turned it off, …" or "The plan of the organization doesn't
    // include it.", each with what else holds for it.
    [GeneratedRegex(@"^\s*(?:This deployment |The plan of the organization )")]
    private static partial Regex Reason();

    // A deployment that turned the kind or the level off, a plan without it, and a deployment that isn't set up for the
    // level or for Federated machines.
    [GeneratedRegex(@"^\s*(?:This deployment doesn't offer |The plan of the organization '[^']*' doesn't include |The protection level '[A-Za-z]+' is not configured in this deployment\.|Federated machine access is not configured for this deployment\.)")]
    private static partial Regex Refusal();
}
