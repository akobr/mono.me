using _42.Platform.UI.Admin.Automation.Data;
using _42.Platform.UI.Admin.Automation.Pages;
using _42.Testing.UI.Automation;
using _42.Testing.UI.Automation.Runtime.TUnit;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Configurations;

// Create and Delete: the first own configuration of an annotation (Create empty, Start from template, the New
// configuration dialog of the list) and Delete own with the typed key.
[Area(Area.Configurations)]
public sealed class ConfigurationCreateTests : PlatformTest
{
    // The model of Configurations_SetDocument_EffectiveShowsIt (JsonModels).
    public static IEnumerable<TestDataRow<ConfigurationModel>> Documents()
        => JsonModels.Read<ConfigurationModel>(typeof(ConfigurationCreateTests), nameof(Configurations_SetDocument_EffectiveShowsIt));

    // The model of Configurations_NewDialog_OffersOnlyKeysWithoutConfiguration (JsonModels).
    public static IEnumerable<TestDataRow<ConfigurationFilterModel>> NewConfigurations()
        => JsonModels.Read<ConfigurationFilterModel>(typeof(ConfigurationCreateTests), nameof(Configurations_NewDialog_OffersOnlyKeysWithoutConfiguration));

    // The model of Configurations_StartFromTemplate_CopiesTypeTemplate (JsonModels).
    public static IEnumerable<TestDataRow<TypeTemplateModel>> Templates()
        => JsonModels.Read<TypeTemplateModel>(typeof(ConfigurationCreateTests), nameof(Configurations_StartFromTemplate_CopiesTypeTemplate));

    // The model of Configurations_DeleteOwn_NeedsTypedKey (JsonModels).
    public static IEnumerable<TestDataRow<DeleteOwnModel>> Deletions()
        => JsonModels.Read<DeleteOwnModel>(typeof(ConfigurationCreateTests), nameof(Configurations_DeleteOwn_NeedsTypedKey));

    // CFG-CRE-01: Create empty, save a JSON document, and the Effective tab shows it.
    // A new responsibility (Bulk create) gets an empty configuration (v1, {}), then a document with a generated value in
    // the JSON editor (3 changes); after the save (v2) the Effective tab shows every value of the document. A
    // responsibility has no ancestors and, usually, no type schema or template, so the test depends on none of the
    // target's modeling. The document comes from the JSON model (ConfigurationCreateTests.json).
    [Test]
    [MethodDataSource(nameof(Documents))]
    [Elementary]
    [TestCase(3)]
    [UserRole(Role.Editor)]
    public async Task Configurations_SetDocument_EffectiveShowsIt(ConfigurationModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("key", PlatformData.AnnotationKey(PlatformData.Responsibility));
        Placeholders.Set("probe", PlatformData.Slug());
        var model = Fill(declared);
        var key = model.Annotation;

        var annotations = new AnnotationsPage(App, Routes);
        await annotations.OpenAsync();
        await annotations.BulkCreateAsync(key);

        var configuration = new ConfigurationDetail(App, Routes);
        await Step(1, "Open the key's configuration");
        await configuration.OpenAsync(key);
        await Expect(configuration.NoConfigurationHeading).ToBeVisibleAsync();
        await Expect(configuration.CreateEmptyButton).ToBeVisibleAsync();
        await Expect(configuration.StartFromTemplateButton).ToBeVisibleAsync();

        await Step(2, "Click \"Create empty\"");
        await configuration.CreateEmptyAsync();
        await Expect(App.Toast("Configuration created")).ToBeVisibleAsync();
        await configuration.Document.ExpectTextAsync("{}");
        await Expect(configuration.VersionBadge(1)).ToBeVisibleAsync();

        await Step(3, "Replace the editor text with the document");
        await configuration.SetDocumentAsync(ConfigurationText.Indented(model.Document));
        await Expect(configuration.Changes(model.Document.Count)).ToBeVisibleAsync();
        await Expect(configuration.SaveButton).ToBeEnabledAsync();

        await Step(4, "Press Ctrl/Cmd+S in the editor");
        await configuration.SaveAsync(2);
        await Expect(configuration.VersionBadge(2)).ToBeVisibleAsync();
        await Expect(configuration.ChangeCounter).ToHaveCountAsync(0);

        await Step(5, "Click the tab \"Effective\"");
        var effective = await configuration.OpenEffectiveAsync();
        foreach (var (name, _) in model.Document)
        {
            await Expect(effective).ToContainTextAsync(ConfigurationText.Member(model.Document, name));
        }
    }

    // CFG-CRE-02: New configuration offers only annotations without their own configuration.
    // A new responsibility has no configuration, so the filtered list is empty and its empty state's New configuration
    // offers the key; Open editor (by Enter, the focus moved to it) opens its empty configuration with the filter kept.
    // Once Create empty stored v1, the list shows the row with v1 and the dialog no longer offers the key. The key and
    // the filter come from the JSON model (ConfigurationCreateTests.json).
    [Test]
    [MethodDataSource(nameof(NewConfigurations))]
    [TestCase(63)]
    [UserRole(Role.Editor)]
    public async Task Configurations_NewDialog_OffersOnlyKeysWithoutConfiguration(ConfigurationFilterModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("key", PlatformData.AnnotationKey(PlatformData.Responsibility));
        var model = Fill(declared);
        var key = model.Annotation;
        var filter = model.Filter;

        var annotations = new AnnotationsPage(App, Routes);
        await annotations.OpenAsync();
        await annotations.BulkCreateAsync(key);

        var list = new ConfigurationsPage(App, Routes);
        await Step(1, "Open the configurations filtered by the key");
        await list.OpenFilteredAsync(filter);
        await Expect(list.NoMatchHeading).ToBeVisibleAsync();
        await Expect(list.EmptyStateDescription).ToBeVisibleAsync();
        await Expect(list.NewConfigurationButtons).ToHaveCountAsync(2);

        await Step(2, "Click the empty state's \"New configuration\"");
        var dialog = await list.OpenNewConfigurationAsync(list.EmptyStateNewConfigurationButton);
        await Expect(dialog.Description).ToHaveTextAsync($"In {Routes.Organization}/{Routes.Project}, view {Routes.View}.");
        await Expect(dialog.OpenEditorButton).ToBeDisabledAsync();

        await Step(3, "Click \"Annotation\" and search the key");
        await dialog.SearchAsync(key);
        await Expect(dialog.Option(key)).ToBeVisibleAsync();
        await Step(4, "Click the option");
        await dialog.Option(key).ClickAsync();
        await Expect(dialog.AnnotationTrigger).ToHaveTextAsync(key);
        await Expect(dialog.OpenEditorButton).ToBeEnabledAsync();
        await Expect(dialog.OpenEditorButton).ToBeFocusedAsync();

        await Step(5, "Press Enter");
        await App.Page.Keyboard.PressAsync("Enter");
        await Expect(dialog.Root).ToBeHiddenAsync();
        await App.ExpectAtAsync(Routes.Configuration(key));
        await App.ExpectQueryAsync("q", filter);
        var configuration = new ConfigurationDetail(App, Routes);
        await Expect(configuration.NoConfigurationHeading).ToBeVisibleAsync();

        await Step(6, "Click \"Create empty\"");
        await configuration.CreateEmptyAsync();
        await Expect(App.Toast("Configuration created")).ToBeVisibleAsync();
        await Expect(configuration.VersionBadge(1)).ToBeVisibleAsync();

        await Step(7, "Close the detail");
        await configuration.ConfigurationPanel.CloseAsync();
        await App.ExpectAtAsync(Routes.Configurations);
        await App.ExpectQueryAsync("q", filter);
        if (list.HasGridLayout)
        {
            await Expect(list.ItemCell(key, ConfigurationsPage.VersionColumn)).ToHaveTextAsync("v1");
        }
        else
        {
            await Expect(list.Item(key).GetByText("v1", new() { Exact = true })).ToBeVisibleAsync();
        }

        await Step(8, "Click \"New configuration\" and search the key again, then cancel");
        dialog = await list.OpenNewConfigurationAsync(list.NewConfigurationButton);
        await dialog.SearchAsync(key);
        await Expect(dialog.Option(key)).ToHaveCountAsync(0);

        // The search's list is open over the dialog: Escape closes it first, then Cancel closes the dialog.
        await App.Page.Keyboard.PressAsync("Escape");
        await Expect(dialog.Search).ToBeHiddenAsync();

        // Its state, not only that it shows: a dialog that Escape closes too stays visible while it fades out.
        await Because("Escape leaves the dialog open");
        await Expect(dialog.Root).ToHaveAttributeAsync("data-state", "open");
        await dialog.CancelAsync();
    }

    // CFG-CRE-03: Start from template copies the type template, and Create empty still inherits it.
    // A type template changes every Responsibility configuration of its view, so the test sets it in a project of its
    // own: Start from template stores the template as A's own v1, while B's empty own configuration still shows every
    // value of the template in Effective (the template is merged before the own content). The project, the template and
    // the keys come from the JSON model (ConfigurationCreateTests.json).
    [Test]
    [MethodDataSource(nameof(Templates))]
    [TestCase(74)]
    [UserRole(Role.Owner)]
    [DisposableProject]
    public async Task Configurations_StartFromTemplate_CopiesTypeTemplate(TypeTemplateModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("disposable-project", PlatformData.ProjectKey());
        Placeholders.Set("a", PlatformData.AnnotationKey(PlatformData.Responsibility));
        Placeholders.Set("b", PlatformData.AnnotationKey(PlatformData.Responsibility));
        var model = Fill(declared);
        var first = model.FromTemplate;
        var second = model.Empty;

        await Step(1, "Create the project");
        var project = await CreateDisposableProjectAsync(project: model.Project);

        await Step(2, "Create the responsibility template");
        var templates = new ModelingTemplatePage(App, project);
        await templates.OpenAsync(PlatformData.Responsibility);
        await templates.CreateAsync(ConfigurationText.Indented(model.Template));

        await Step(3, "Bulk create A and B");
        var annotations = new AnnotationsPage(App, project);
        await annotations.OpenAsync();
        var bulk = await annotations.OpenBulkCreateAsync();
        await bulk.EnterKeysAsync(first, second);
        await bulk.CreateAsync(2);
        await Expect(bulk.Result).ToHaveTextAsync("Created 2 annotations.");
        await bulk.CloseAsync();

        var configuration = new ConfigurationDetail(App, project);
        await Step(4, "Open A's configuration");
        await configuration.OpenAsync(first);
        await Expect(configuration.NoConfigurationHeading).ToBeVisibleAsync();
        await Expect(configuration.CreateEmptyButton).ToBeVisibleAsync();
        await Expect(configuration.StartFromTemplateButton).ToBeVisibleAsync();

        await Step(5, "Click \"Start from template\"");
        await configuration.StartFromTemplateAsync();
        await Expect(App.Toast("Configuration created")).ToBeVisibleAsync();
        await Expect(configuration.VersionBadge(1)).ToBeVisibleAsync();

        await Step(6, "Click \"JSON\"");
        await configuration.JsonMode.ClickAsync();
        await App.ExpectQueryAsync("format", "json");
        foreach (var (name, _) in model.Template)
        {
            await Expect(configuration.Editor).ToContainTextAsync(ConfigurationText.Member(model.Template, name));
        }

        await Step(7, "Open B's configuration and click \"Create empty\"");
        await configuration.OpenAsync(second);
        await configuration.CreateEmptyAsync();
        await Expect(App.Toast("Configuration created")).ToBeVisibleAsync();
        await configuration.Document.ExpectTextAsync("{}");

        await Step(8, "Click the tab \"Effective\"");
        var effective = await configuration.OpenEffectiveAsync();
        foreach (var (name, _) in model.Template)
        {
            await Expect(effective).ToContainTextAsync(ConfigurationText.Member(model.Template, name));
        }
    }

    // CFG-CRE-04: Delete own needs the typed key and returns to the empty state.
    // Delete own asks for the key: Cancel keeps the configuration, a wrong text keeps Delete disabled, the key enables
    // it. The delete returns the Edit tab to "No configuration yet", and Close goes back to the filtered list, now
    // empty. Version numbers after the delete are not checked: the mock drops the history, a deployed API may keep it.
    // The document, the filter and the wrong text come from the JSON model (ConfigurationCreateTests.json).
    [Test]
    [MethodDataSource(nameof(Deletions))]
    [TestCase(81)]
    [UserRole(Role.Editor)]
    public async Task Configurations_DeleteOwn_NeedsTypedKey(DeleteOwnModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("key", PlatformData.AnnotationKey(PlatformData.Responsibility));
        Placeholders.Set("probe", PlatformData.Slug());
        var model = Fill(declared);
        var key = model.Annotation;
        var filter = model.Filter;

        var annotations = new AnnotationsPage(App, Routes);
        await annotations.OpenAsync();
        await annotations.BulkCreateAsync(key);

        var configuration = new ConfigurationDetail(App, Routes);
        await configuration.OpenFilteredAsync(key, filter);
        await configuration.CreateEmptyAsync();
        await Expect(App.Toast("Configuration created")).ToBeVisibleAsync();
        await configuration.SetDocumentAsync(ConfigurationText.Indented(model.Document));
        await configuration.SaveAsync(2);

        var confirmation = configuration.DeleteOwnDialog(key);
        await Step(1, "Click \"Delete own\"");
        await configuration.DeleteOwnButton.ClickAsync();
        await confirmation.ExpectOpenAsync();
        await Expect(confirmation.Description).ToHaveTextAsync("Only the own content is deleted; values inherited from ancestors and the template remain.");
        await Expect(confirmation.Button("Delete")).ToBeDisabledAsync();

        await Step(2, "Click \"Cancel\"");
        await confirmation.CancelAsync();
        await Expect(configuration.Editor).ToBeVisibleAsync();
        await Expect(configuration.VersionBadge(2)).ToBeVisibleAsync();

        await Step(3, "Click \"Delete own\" again and type x");
        await configuration.DeleteOwnButton.ClickAsync();
        await confirmation.ExpectOpenAsync();
        var typed = confirmation.Root.GetByRole(AriaRole.Textbox, new() { Name = $"Type {key} to confirm", Exact = true });
        await typed.FillAsync(model.WrongConfirmation);
        await Expect(confirmation.Button("Delete")).ToBeDisabledAsync();

        await Step(4, "Type the key");
        await typed.FillAsync(key);
        await Expect(confirmation.Button("Delete")).ToBeEnabledAsync();

        await Step(5, "Click \"Delete\"");
        await confirmation.ConfirmAsync("Delete");
        await Expect(App.Toast("Own configuration deleted; inherited values remain")).ToBeVisibleAsync();
        await Expect(configuration.NoConfigurationHeading).ToBeVisibleAsync();
        await Expect(configuration.CreateEmptyButton).ToBeVisibleAsync();

        await Step(6, "Close the detail");

        // Nothing was edited, so leaving asks nothing: the editor no longer takes the echo of the {} it shows after the
        // delete for an edit (424-158).
        var list = new ConfigurationsPage(App, Routes);
        await Expect(Page).Not.ToHaveTitleAsync(DiscardChangesDialog.DirtyTitle());
        await configuration.ConfigurationPanel.CloseAsync();
        await Expect(new DiscardChangesDialog(App).Root).ToHaveCountAsync(0);
        await App.ExpectAtAsync(Routes.Configurations);
        await App.ExpectQueryAsync("q", filter);
        await Expect(list.NoMatchHeading).ToBeVisibleAsync();
    }
}
