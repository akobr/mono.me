using _42.Platform.UI.Admin.AutomationTests.Pages;
using _42.Testing.UI.Automation;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Navigation;

// Keyboard Shortcuts: the help ("?", the user menu and the palette) and the go-to chains (g a, g c, g g, g o, g s, g t,
// g e), which open the sections of the last view. The app ignores its shortcuts while a text box has the focus, so a
// test blurs it first (App.PressShortcutAsync).
[Area(Area.Navigation)]
public sealed class NavigationShortcutTests : PlatformTest
{
    // NAV-KEY-01: The keyboard shortcuts help opens from ?, the user menu and the palette.
    // "?" opens the help with its three groups and its shortcuts, Escape closes it; the user menu's "Keyboard
    // shortcuts" and the palette's action open it too.
    [Test]
    [TestCase(115)]
    public async Task Shortcuts_Help_OpensFromKeyUserMenuAndPalette()
    {
        var annotations = new AnnotationsPage(App, Routes);
        await Step(1, "Open the annotations of the target view and press \"?\"");
        await annotations.OpenAsync();

        var help = new ShortcutsHelpDialog(App);
        await help.OpenWithKeyAsync();
        foreach (var group in new[] { "General", "Go to", "Lists and details" })
        {
            await Expect(help.Group(group)).ToBeVisibleAsync();
        }

        await Step(2, "Read the dialog");
        foreach (var shortcut in new[] { "Command palette", "Toggle the sidebar", "Show this help", "Export & Import", "Close the detail" })
        {
            await Expect(help.Shortcut(shortcut)).ToBeVisibleAsync();
        }

        await Step(3, "Press Escape");
        await help.CloseAsync();

        await Step(4, "Open the user menu");
        var userMenu = await App.OpenUserMenuAsync();
        foreach (var item in new[] { "Account", "Organizations", "Sign out" })
        {
            await Expect(userMenu.GetByRole(AriaRole.Menuitem, new() { Name = item, Exact = true })).ToBeVisibleAsync();
        }

        await Step(5, "Pick \"Keyboard shortcuts\"");

        // Its name ends in its key, "?".
        var shortcutsItem = App.UserMenuItem("Keyboard shortcuts");
        await Expect(shortcutsItem).ToBeVisibleAsync();
        await shortcutsItem.ClickAsync();
        await Expect(help.Root).ToBeVisibleAsync();
        await help.CloseAsync();

        await Step(6, "Follow \"Organizations\" and run \"Keyboard shortcuts\" in the palette");

        // On /orgs, without a catalog, no annotation ranks before the action.
        await App.NavigateAsync("Organizations");
        await App.ExpectAtAsync(Routes.Organizations);
        await App.RunCommandAsync("Keyboard shortcuts");
        await Expect(help.Root).ToBeVisibleAsync();
    }

    // NAV-KEY-02: Go-to shortcuts open the sections of the last view and are ignored in text boxes.
    // The chains open the view's configurations, graph and annotations; typed into the filter they are text and do not
    // navigate; from the organizations, which have no view, the chains open Modeling's tabs of the last view.
    [Test]
    [TestCase(116)]
    public async Task Shortcuts_GoTo_OpenSectionsOfLastView()
    {
        var annotations = new AnnotationsPage(App, Routes);
        await Step(1, "Open the annotations of the target view and press g, then c");
        await annotations.OpenAsync();

        await App.PressShortcutAsync("g", "c");
        await App.ExpectAtAsync(Routes.Configurations);
        await Step(2, "Press g, then g");
        await App.PressShortcutAsync("g", "g");
        await App.ExpectAtAsync(Routes.Graph);
        await Step(3, "Press g, then a");
        await App.PressShortcutAsync("g", "a");
        await App.ExpectAtAsync(Routes.Annotations);

        await Step(4, "Click \"Filter annotations\" and type \"gc\"");

        // Once the filter applied (?q=gc, debounced), a navigation of the chain would have happened already.
        await annotations.Filter.ClickAsync();
        await Page.Keyboard.TypeAsync("gc");
        await Expect(annotations.Filter).ToHaveValueAsync("gc");
        await App.ExpectQueryAsync("q", "gc");
        await App.ExpectAtAsync(Routes.Annotations);

        await Step(5, "Clear the filter, leave the text box and press g, then o");
        await annotations.FilterAsync(string.Empty);
        await App.PressShortcutAsync("g", "o");
        await App.ExpectAtAsync(Routes.Organizations);

        // A Reader or a Contributor of a live target sees the lock of Export & Import; the URLs hold.
        await Step(6, "Press g, then s");
        await App.PressShortcutAsync("g", "s");
        await App.ExpectAtAsync(Routes.ModelingTab("schemas"));

        await Step(7, "Press g, then t, then g, then e");
        await App.PressShortcutAsync("g", "t");
        await App.ExpectAtAsync(Routes.ModelingTab("templates"));
        await App.PressShortcutAsync("g", "e");
        await App.ExpectAtAsync(Routes.ModelingTab("export-import"));
    }
}
