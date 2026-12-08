using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace _42.Platform.UI.Admin.AutomationTests.Pages;

// The Organizations and Projects section's part of the project's settings: the Danger zone (ProjectDangerZone.vue,
// 424-390), the last section of the page (section#danger-zone, the target of settings#danger-zone), only for an Owner of
// the project or of its organization: the heading "Danger zone", "Delete project" with its text, and the button "Delete
// project", which opens the deletion dialog "Delete <org>.<project>?" (DeletionDialog) once a recent sign-in is known.
// A done delete reads the account again, opens the organization's overview (Organizations when nothing of the
// organization is left) and toasts "Project <org>.<project> deleted" with "Restorable in the organization's settings
// until <date>." and "Undo" while the deletion is pending.
public sealed partial class ProjectSettingsPage
{
    public const string DangerZoneText =
        "Deletes the project with its views, annotations, configurations, values, machines and members. It can be restored from the organization's settings until the purge starts; then it is gone for good.";

    // The description of the deletion dialog of a project.
    public const string DeleteProjectDescription =
        "The project is gone for everyone at once. Its Owners and the Owners of the organization can restore it until the purge starts; then everything in it is removed for good.";

    public const string DeleteProjectLabel = "Delete project";

    // section#danger-zone; none below Owner.
    public ILocator DangerZone => app.Page.Locator("section#danger-zone");

    public ILocator DangerZoneHeading => app.Page.GetByRole(AriaRole.Heading, new() { Name = "Danger zone", Exact = true, Level = 2 });

    public ILocator DangerZoneDescription => DangerZone.GetByText(DangerZoneText, new() { Exact = true });

    // The button of the Danger zone (the deletion dialog's confirm button has the same label).
    public ILocator DeleteProjectButton => DangerZone.GetByRole(AriaRole.Button, new() { Name = DeleteProjectLabel, Exact = true });

    // The deletion dialog of the project of the routes.
    public DeletionDialog DeleteProjectDialog => new(app, $"{routes.Organization}.{routes.Project}");

    // Clicks "Delete project" and returns once its dialog shows.
    public async Task<DeletionDialog> OpenDeleteProjectAsync()
    {
        await DeleteProjectButton.ClickAsync();
        var dialog = DeleteProjectDialog;
        await dialog.Dialog.ExpectOpenAsync();
        return dialog;
    }

    // Deletes the project: "Delete project", its key typed and "Delete project" in the dialog; returns once the dialog
    // closed (the deletion is done and the app leaves the page).
    public async Task DeleteProjectAsync()
    {
        var dialog = await OpenDeleteProjectAsync();
        await dialog.Dialog.TypeAndConfirmAsync(DeleteProjectLabel);
        await Expect(dialog.Root).ToBeHiddenAsync();
    }
}
