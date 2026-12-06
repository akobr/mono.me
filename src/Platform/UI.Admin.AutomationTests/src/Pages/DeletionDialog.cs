using Microsoft.Playwright;

namespace _42.Platform.UI.Admin.AutomationTests.Pages;

// The deletion of an organization, a project or a view and "Delete now" of a deleted one (DeletionDialog.vue, 424-390),
// in the shape of ConfirmDialog (Dialog): the modal named "Delete <name>?" ("Delete <name> now?" for Delete now), its
// description as the accessible description, the textbox "Type <name> to confirm" whose placeholder is the name (an
// organization's or a project's key, a view's name), "Cancel" and the confirm button ("Delete organization", "Delete
// project", "Delete view" or "Delete now"), disabled until the trimmed input equals the name. A delete first shows what
// goes: "It deletes" over the counts of the API's preview ("0 annotations", "1 view", …; the views of a project always,
// the other counts when not zero, annotations and configurations always), and for an organization the warning "Every
// project of the organization goes with it (<n>)" with the key of every project. Delete now shows no counts. A refusal
// of the API stays in the dialog as an alert (the exhibition, a recent sign-in, …); a done deletion closes it.
public sealed class DeletionDialog
{
    public DeletionDialog(App app, string name, bool now = false)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        Name = name;
        Dialog = new ConfirmDialog(app, now ? $"Delete {name} now?" : $"Delete {name}?");
    }

    // What the dialog asks to type: the key of an organization or a project, the name of a view.
    public string Name { get; }

    // The confirmation itself: Root, Description, ConfirmationInput, Button(label), CancelAsync, TypeAndConfirmAsync.
    public ConfirmDialog Dialog { get; }

    public ILocator Root => Dialog.Root;

    public ILocator Description => Dialog.Description;

    // The textbox of the typed confirmation, labelled "Type <name> to confirm".
    public ILocator ConfirmationInput => Dialog.ConfirmationInput;

    // "It deletes", over the counts of the preview; none for Delete now.
    public ILocator CountsHeading => Root.GetByText("It deletes", new() { Exact = true });

    // An alert of the dialog: a refusal of the API, or the preview that could not be counted.
    public ILocator Alert => Root.GetByRole(AriaRole.Alert);

    // A count of the preview by its exact text, e.g. "0 annotations" or "1 view".
    public ILocator Count(string text)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        return Root.GetByText(text, new() { Exact = true });
    }

    // The warning of an organization's deletion: "Every project of the organization goes with it (<count>)".
    public ILocator ProjectsWarning(int count)
    {
        return Root.GetByText($"Every project of the organization goes with it ({count})", new() { Exact = true });
    }

    // A project the warning lists, by its key "<org>.<project>".
    public ILocator ListedProject(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        return Root.GetByRole(AriaRole.Listitem).Filter(new() { HasTextRegex = NuxtLocators.Exactly(key) });
    }

    // The confirm button by its exact label ("Delete project", "Delete now", …).
    public ILocator ConfirmButton(string label)
    {
        return Dialog.Button(label);
    }
}
