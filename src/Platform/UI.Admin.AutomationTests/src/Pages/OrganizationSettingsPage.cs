using System.Text.RegularExpressions;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace _42.Platform.UI.Admin.AutomationTests.Pages;

// /<organization>/settings (pages/[org]/settings.vue, 424-390), "Organization settings" in the navigation, for the
// Owners of the organization; everyone else sees the lock "Owners only" ("The settings of the organization are for its
// Owners.") and the page asks the API for nothing. Two sections:
// - "Recently deleted": the open deletions of the organization's projects that the user may manage (GET
//   v1/access/deletions), newest first, each an item with the key, the badge "project" (or "organization"), "Deleted
//   <when> by <who>." and the state of its purge ("The purge starts on <date>.", "The purge starts within a minute."
//   after Delete now, "The purge has started."), "Restore" while it is restorable and "Delete now" until the purge
//   started; "Nothing of this organization was deleted recently." without any. Restore toasts "Project <key>
//   restored"; Delete now opens the dialog "Delete <key> now?" (DeletionDialog) and toasts "The purge of project <key>
//   starts". The API purges within minutes, the mock at once; the list is read again after an action, not by itself.
// - "Danger zone": "Delete organization" with its text and button, which opens the dialog "Delete <org>?" with every
//   project of the organization; a done delete opens /orgs with the toast "Organization <org> deleted" and
//   "Restorable on Organizations until <date>.".
public sealed partial class OrganizationSettingsPage(App app, AppRoutes routes)
{
    public const string RecentlyDeletedText = "Deleted projects stay restorable until their purge starts; then they are gone for good.";

    public const string NothingDeletedText = "Nothing of this organization was deleted recently.";

    public const string DangerZoneText =
        "Deletes the organization with every project in it, members or not. It can be restored from Organizations until the purge starts; then it is gone for good.";

    public const string OwnersOnlyText = "The settings of the organization are for its Owners.";

    public const string DeleteOrganizationLabel = "Delete organization";

    public ILocator RecentlyDeletedHeading => app.Page.GetByRole(AriaRole.Heading, new() { Name = "Recently deleted", Exact = true, Level = 2 });

    // The section of Recently deleted: the one with its heading.
    public ILocator RecentlyDeleted => app.Page.Locator("section").Filter(new() { Has = RecentlyDeletedHeading });

    public ILocator NothingDeleted => RecentlyDeleted.GetByText(NothingDeletedText, new() { Exact = true });

    // The list of Recently deleted once it loaded: the items, the empty text or the error state with "Retry".
    public ILocator RecentlyDeletedLoaded => RecentlyDeleted.GetByRole(AriaRole.List)
        .Or(NothingDeleted)
        .Or(RecentlyDeleted.GetByRole(AriaRole.Button, new() { Name = "Retry", Exact = true }))
        .First;

    public ILocator DangerZone => app.Page.Locator("section#danger-zone");

    public ILocator DangerZoneDescription => DangerZone.GetByText(DangerZoneText, new() { Exact = true });

    public ILocator DeleteOrganizationButton => app.Page.GetByRole(AriaRole.Button, new() { Name = DeleteOrganizationLabel, Exact = true });

    // The lock below Owner.
    public ILocator OwnersOnlyHeading => app.Page.GetByRole(AriaRole.Heading, new() { Name = "Owners only", Exact = true });

    public ILocator OwnersOnly => app.Page.GetByText(OwnersOnlyText, new() { Exact = true });

    // The deletion dialog of the organization of the routes.
    public DeletionDialog DeleteOrganizationDialog => new(app, routes.Organization);

    // An item of Recently deleted by the key of the deleted project or organization.
    public ILocator DeletedItem(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        return RecentlyDeleted.GetByRole(AriaRole.Listitem).Filter(new() { Has = app.Page.GetByText(key, new() { Exact = true }) });
    }

    // The badge of an item: "project" or "organization".
    public ILocator DeletedItemBadge(string key, string badge)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(badge);
        return DeletedItem(key).GetByText(badge, new() { Exact = true });
    }

    public ILocator RestoreButton(string key)
    {
        return DeletedItem(key).GetByRole(AriaRole.Button, new() { Name = "Restore", Exact = true });
    }

    public ILocator DeleteNowButton(string key)
    {
        return DeletedItem(key).GetByRole(AriaRole.Button, new() { Name = "Delete now", Exact = true });
    }

    // Opens the page and returns once its sections or the lock show.
    public async Task OpenAsync()
    {
        await app.GotoAsync(routes.OrganizationSettings);
        await app.WaitForReadyAsync();
        await Expect(RecentlyDeletedHeading.Or(OwnersOnlyHeading).First).ToBeVisibleAsync();
    }

    // Clicks "Delete organization" and returns once its dialog shows.
    public async Task<DeletionDialog> OpenDeleteOrganizationAsync()
    {
        await DeleteOrganizationButton.ClickAsync();
        var dialog = DeleteOrganizationDialog;
        await dialog.Dialog.ExpectOpenAsync();
        return dialog;
    }

    // Clicks "Delete now" of the item and returns once the dialog "Delete <key> now?" shows.
    public async Task<DeletionDialog> OpenDeleteNowAsync(string key)
    {
        await DeleteNowButton(key).ClickAsync();
        var dialog = new DeletionDialog(app, key, now: true);
        await dialog.Dialog.ExpectOpenAsync();
        return dialog;
    }

    // Waits until Recently deleted no longer lists the key, its purge ended: the API's worker purges within minutes of a
    // purge request (at the earliest two minutes after the delete), and the page reads the list only when it loads or
    // after an action, so it is loaded again until the item is gone, within the timeout.
    public async Task WaitUntilPurgedAsync(string key, TimeSpan timeout)
    {
        var deadline = DateTimeOffset.UtcNow + timeout;
        while (true)
        {
            await Expect(RecentlyDeletedLoaded).ToBeVisibleAsync(new() { Timeout = app.ApiTimeoutMs });
            try
            {
                // Each look waits a while for the item to go, so the page loads again at that pace.
                await Expect(DeletedItem(key)).ToHaveCountAsync(0, new() { Timeout = 10_000 });
                return;
            }
            catch (PlaywrightException) when (DateTimeOffset.UtcNow < deadline)
            {
                await app.Page.ReloadAsync();
                await app.WaitForReadyAsync();
            }
            catch (PlaywrightException exception)
            {
                var state = await DeletedItem(key).AllInnerTextsAsync();
                throw new TimeoutException($"Recently deleted of {routes.Organization} still lists {key} after {timeout.TotalMinutes:F0} minutes: {string.Join(" | ", state.Select(text => WhiteSpace().Replace(text, " ").Trim()))}", exception);
            }
        }
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhiteSpace();
}
