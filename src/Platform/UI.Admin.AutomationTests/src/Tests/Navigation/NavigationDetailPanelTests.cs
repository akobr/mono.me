using _42.Platform.UI.Admin.Automation.Data;
using _42.Platform.UI.Admin.Automation.Pages;
using _42.Testing.UI.Automation;
using _42.Testing.UI.Automation.Runtime.TUnit;
using static Microsoft.Playwright.Assertions;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Navigation;

// Detail Panel: the frame of a detail beside its list (components/shell/DetailPanel.vue), shown on an annotation the
// test creates. From 768 px it is an overlay that can go full screen, from 1024 px it can be pinned beside the list and
// resized by keyboard; below 768 px it always covers the list. The mode and the width are preferences of the browser,
// so they apply to every detail opened after, and every test starts from a fresh context: an overlay 40 % wide.
[Area(Area.Navigation)]
public sealed class NavigationDetailPanelTests : PlatformTest
{
    // The model of DetailPanel_PinAndResize_KeptForEveryDetail (JsonModels).
    public static IEnumerable<TestDataRow<AnnotationSearchModel>> PinnedAnnotations()
        => JsonModels.Read<AnnotationSearchModel>(typeof(NavigationDetailPanelTests), nameof(DetailPanel_PinAndResize_KeptForEveryDetail));

    // The model of DetailPanel_FullScreen_SurvivesReload (JsonModels).
    public static IEnumerable<TestDataRow<AnnotationSearchModel>> FullScreenAnnotations()
        => JsonModels.Read<AnnotationSearchModel>(typeof(NavigationDetailPanelTests), nameof(DetailPanel_FullScreen_SurvivesReload));

    // The model of DetailPanel_Phone_CoversListUntilBack (JsonModels).
    public static IEnumerable<TestDataRow<AnnotationSearchModel>> PhoneAnnotations()
        => JsonModels.Read<AnnotationSearchModel>(typeof(NavigationDetailPanelTests), nameof(DetailPanel_Phone_CoversListUntilBack));

    // NAV-DET-01: The detail pins, resizes by keyboard and keeps its mode for every detail.
    // A new responsibility's detail opens as an overlay 40 % wide; pinned, its separator widens it by keyboard and a
    // double-click resets it, Escape on the separator closes it with the list's filter kept, and the pinned mode comes
    // back for the annotation and for a template of Modeling after a reload, until it is unpinned there. The
    // responsibility and the filter that finds it come from the JSON model (NavigationDetailPanelTests.json).
    [Test]
    [MethodDataSource(nameof(PinnedAnnotations))]
    [TestCase(142)]
    [UserRole(Role.Editor)]
    [DesktopOnly]
    public async Task DetailPanel_PinAndResize_KeptForEveryDetail(AnnotationSearchModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("key", PlatformData.AnnotationKey(PlatformData.Responsibility));
        var model = Fill(declared);
        var key = model.Annotation;

        await Step(1, "Open the annotations, bulk-create a responsibility, filter by its key and click its row");
        var annotations = await OpenCreatedAnnotationAsync(model);
        var panel = new AnnotationDetail(App, Routes).Panel;
        await panel.ExpectModeAsync(DetailPanel.OverlayMode);
        await Expect(panel.ResizeSeparator).ToHaveAttributeAsync("aria-valuenow", "40");

        await Step(2, "Click \"Pin the detail\"");
        await panel.PinButton.ClickAsync();
        await panel.ExpectModeAsync(DetailPanel.PinnedMode);
        await Expect(panel.UnpinButton).ToBeVisibleAsync();

        await Step(3, "Focus the separator \"Resize the detail\" and press ArrowLeft 5 times");

        // ArrowLeft widens the detail by 2 % of the list's group.
        await panel.ResizeSeparator.FocusAsync();
        for (var press = 0; press < 5; press++)
        {
            await Page.Keyboard.PressAsync("ArrowLeft");
        }

        await Expect(panel.ResizeSeparator).ToHaveAttributeAsync("aria-valuenow", "50");
        await Step(4, "Double-click the separator");
        await panel.ResizeSeparator.DblClickAsync();
        await Expect(panel.ResizeSeparator).ToHaveAttributeAsync("aria-valuenow", "40");

        await Step(5, "Press Escape on the separator");

        // The separator is inside the panel and no control, so Escape closes the detail there.
        await Expect(panel.ResizeSeparator).ToBeFocusedAsync();
        await Page.Keyboard.PressAsync("Escape");
        await Expect(App.DetailPanels).ToHaveCountAsync(0);
        await App.ExpectAtAsync(Routes.Annotations);
        await App.ExpectQueryAsync("q", model.Search);

        await Step(6, "Click the annotation's row again");
        await annotations.Item(key).ClickAsync();
        await App.ExpectAtAsync(Routes.Annotation(key));
        await panel.ExpectModeAsync(DetailPanel.PinnedMode);
        await Expect(panel.UnpinButton).ToBeVisibleAsync();

        await Step(7, "Open the template of the responsibilities by its address");

        // Opened by its address, so the mode comes from the browser's preferences, not from the page.
        var templates = new ModelingTemplatePage(App, Routes);
        await templates.OpenAsync(PlatformData.Responsibility);
        await templates.Panel.ExpectModeAsync(DetailPanel.PinnedMode);
        await Expect(templates.Panel.UnpinButton).ToBeVisibleAsync();
        await Step(8, "Click \"Unpin the detail\"");
        await templates.Panel.UnpinButton.ClickAsync();
        await templates.Panel.ExpectModeAsync(DetailPanel.OverlayMode);
        await Expect(templates.Panel.PinButton).ToBeVisibleAsync();
    }

    // NAV-DET-02: The detail goes full screen and stays so after a reload.
    // A new responsibility's detail in full screen replaces the list (its filter hidden) and has neither the pin nor
    // the separator; reloaded by its address it is still full screen, and back as an overlay the list shows again until
    // "Close the detail" removes the detail. The responsibility and the filter that finds it come from the JSON model
    // (NavigationDetailPanelTests.json).
    [Test]
    [MethodDataSource(nameof(FullScreenAnnotations))]
    [TestCase(143)]
    [UserRole(Role.Editor)]
    [DesktopOnly]
    public async Task DetailPanel_FullScreen_SurvivesReload(AnnotationSearchModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("key", PlatformData.AnnotationKey(PlatformData.Responsibility));
        var model = Fill(declared);
        var key = model.Annotation;

        await Step(1, "Open the annotations, bulk-create a responsibility, filter by its key and click its row");
        var annotations = await OpenCreatedAnnotationAsync(model);
        var detail = new AnnotationDetail(App, Routes);
        var panel = detail.Panel;
        await panel.ExpectModeAsync(DetailPanel.OverlayMode);

        await Step(2, "Click \"Open in full screen\"");
        await panel.FullScreenButton.ClickAsync();
        await panel.ExpectModeAsync(DetailPanel.FullMode);
        await Expect(annotations.Filter).ToBeHiddenAsync();
        await Expect(panel.PinButton).ToHaveCountAsync(0);
        await Expect(panel.ResizeSeparator).ToHaveCountAsync(0);
        await Expect(panel.ExitFullScreenButton).ToBeVisibleAsync();

        await Step(3, "Reload the detail's address");
        await App.GotoAsync(Routes.Annotation(key));
        await Expect(detail.Identity).ToHaveTextAsync(key);
        await panel.ExpectModeAsync(DetailPanel.FullMode);

        await Step(4, "Click \"Exit full screen\"");
        await panel.ExitFullScreenButton.ClickAsync();
        await panel.ExpectModeAsync(DetailPanel.OverlayMode);
        await Expect(annotations.Filter).ToBeVisibleAsync();

        await Step(5, "Click \"Close the detail\"");

        // The reload opened the detail without the list's filter, so the list comes back without one.
        await detail.CloseButton.ClickAsync();
        await Expect(App.DetailPanels).ToHaveCountAsync(0);
        await App.ExpectAtAsync(Routes.Annotations);
        await App.ExpectQueryAsync("q", null);
    }

    // NAV-DET-03: On a phone the detail covers the list until Back to the list.
    // Below 768 px a new responsibility's detail is always full screen, without the frame's wide-screen buttons and
    // with the list's navbar hidden behind it; "Back to the list" returns to the filtered list, and after a direct load
    // of the detail to the list without a filter. The responsibility and the filter that finds it come from the JSON model
    // (NavigationDetailPanelTests.json).
    [Test]
    [MethodDataSource(nameof(PhoneAnnotations))]
    [TestCase(144)]
    [UserRole(Role.Editor)]
    [PhoneOnly]
    public async Task DetailPanel_Phone_CoversListUntilBack(AnnotationSearchModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("key", PlatformData.AnnotationKey(PlatformData.Responsibility));
        var model = Fill(declared);
        var key = model.Annotation;

        await Step(1, "Open the annotations, bulk-create a responsibility and filter by its key");
        var annotations = new AnnotationsPage(App, Routes);
        await annotations.OpenAsync();
        await annotations.BulkCreateAsync(key);
        await annotations.FilterAsync(model.Search);
        await Expect(annotations.Item(key)).ToBeVisibleAsync();

        await Step(2, "Tap the item");
        var detail = new AnnotationDetail(App, Routes);
        var panel = detail.Panel;
        await annotations.Item(key).ClickAsync();
        await App.ExpectAtAsync(Routes.Annotation(key));
        await panel.ExpectModeAsync(DetailPanel.FullMode);
        await Expect(detail.BackToTheListButton).ToBeVisibleAsync();

        await Step(3, "Look at the frame");

        // "Close the detail" is in the header but hidden below md; the others are not rendered there.
        await Expect(panel.FullScreenButton).ToHaveCountAsync(0);
        await Expect(panel.PinButton).ToHaveCountAsync(0);
        await Expect(detail.CloseButton).ToBeHiddenAsync();
        await Expect(panel.ResizeSeparator).ToHaveCountAsync(0);
        await Expect(App.OpenNavigationButton).ToBeHiddenAsync();
        await Expect(annotations.Filter).ToBeHiddenAsync();

        await Step(4, "Tap \"Back to the list\"");
        await detail.BackToTheListButton.ClickAsync();
        await App.ExpectAtAsync(Routes.Annotations);
        await App.ExpectQueryAsync("q", model.Search);
        await Expect(annotations.Item(key)).ToBeVisibleAsync();
        await Expect(App.OpenNavigationButton).ToBeVisibleAsync();

        await Step(5, "Open the detail's address directly");
        await detail.OpenAsync(key);
        await panel.ExpectModeAsync(DetailPanel.FullMode);
        await Expect(detail.BackToTheListButton).ToBeVisibleAsync();

        await Step(6, "Tap \"Back to the list\"");
        await detail.BackToTheListButton.ClickAsync();
        await App.ExpectAtAsync(Routes.Annotations);
        await App.ExpectQueryAsync("q", null);
        await Expect(annotations.Filter).ToHaveValueAsync(string.Empty);
    }

    // Opens the annotations, creates the model's responsibility with Bulk create, filters the list by the model's search
    // and opens the detail with a click on its row; returns the list's page.
    private async Task<AnnotationsPage> OpenCreatedAnnotationAsync(AnnotationSearchModel model)
    {
        var annotations = new AnnotationsPage(App, Routes);
        await annotations.OpenAsync();
        await annotations.BulkCreateAsync(model.Annotation);
        await annotations.FilterAsync(model.Search);
        await annotations.Item(model.Annotation).ClickAsync();
        await App.ExpectAtAsync(Routes.Annotation(model.Annotation));
        return annotations;
    }
}
