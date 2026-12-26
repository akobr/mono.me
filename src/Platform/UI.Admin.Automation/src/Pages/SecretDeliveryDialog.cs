using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace _42.Platform.UI.Admin.Automation.Pages;

// The question of "Save machine policy" on Settings (components/secrets/SecretDeliveryDialog.vue, 424-480), asked when
// the save turns off the last credential kind of machines that the project limits its secrets to ("Only these machines
// get secrets" of Allowed levels). Turning a kind off never opens the secrets by itself, so someone has to choose:
// - no other box is ticked: "Keep them closed" (focused; no machine gets secrets then) or "Open secrets to every
//   machine", which unticks the box;
// - the other box stays ticked: "Keep it ticked" (focused) or "Untick the box"; nothing opens to other machines.
// Both save the kinds and show the toast "Machine policy saved", whose description says who gets secrets. "Cancel",
// Escape and the X save nothing. Answer it with Dialog.ConfirmAsync(<label>) or Dialog.CancelAsync().
public sealed partial class SecretDeliveryDialog(App app)
{
    public const string KeepClosedLabel = "Keep them closed";

    public const string OpenToEveryMachineLabel = "Open secrets to every machine";

    public const string KeepTickedLabel = "Keep it ticked";

    public const string UntickLabel = "Untick the box";

    public ConfirmDialog Dialog { get; } = new(app, Title());

    // What each answer does, above the buttons.
    public ILocator Answers => Dialog.Root.GetByTestId("secret-delivery-question");

    // "No kind for federated machines is left", "No kind for machines with a certificate is left" or both machines.
    [GeneratedRegex("^No kind for .+ is left$")]
    private static partial Regex Title();
}
