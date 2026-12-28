using System.Text.RegularExpressions;
using _42.Platform.UI.Admin.Automation.Pages;
using _42.Testing.UI.Automation;
using _42.Testing.UI.Automation.Runtime.TUnit;
using static Microsoft.Playwright.Assertions;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Settings;

// Preferences: the account page's Preferences card (row density, document format, annotation editing, the personal
// date format, "Reset preferences") and its personal Annotation types ("Reset types"), kept in this browser
// (localStorage '2s-admin:preferences'). A personal choice wins over the project's, and the project's over the
// built-in one. The project's settings are saved for everyone in the project, so the tests that set them do it as an
// Owner in a disposable project.
[Area(Area.Settings)]
public sealed partial class SettingsPreferencesTests : PlatformTest
{
    // The model of Preferences_ChangeAndReset_RestoresDefaults (JsonModels).
    public static IEnumerable<TestDataRow<PreferencesModel>> ChangedPreferences()
        => JsonModels.Read<PreferencesModel>(typeof(SettingsPreferencesTests), nameof(Preferences_ChangeAndReset_RestoresDefaults));

    // The model of Preferences_PersonalDateFormat_WinsOverProject (JsonModels).
    public static IEnumerable<TestDataRow<PersonalDateFormatModel>> PersonalDateFormats()
        => JsonModels.Read<PersonalDateFormatModel>(typeof(SettingsPreferencesTests), nameof(Preferences_PersonalDateFormat_WinsOverProject));

    // The model of Preferences_PersonalTypeName_WinsOverProject (JsonModels).
    public static IEnumerable<TestDataRow<PersonalTypeNameModel>> PersonalTypeNames()
        => JsonModels.Read<PersonalTypeNameModel>(typeof(SettingsPreferencesTests), nameof(Preferences_PersonalTypeName_WinsOverProject));

    // SET-PRF-01: Preferences are kept in this browser and 'Reset preferences' restores the defaults.
    // From the defaults of a fresh browser (Compact, JSON, Form, Project default), the changed tabs, the personal date
    // format d mmm yyyy and a personal Execution name stay after a reload, as localStorage holds them; "Reset
    // preferences" brings back every default, the personal types too. The changed preferences come from the JSON model
    // (SettingsPreferencesTests.json).
    [Test]
    [MethodDataSource(nameof(ChangedPreferences))]
    [TestCase(118)]
    public async Task Preferences_ChangeAndReset_RestoresDefaults(PreferencesModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        await Step(1, "Open Account");
        var account = new AccountPage(App, Routes);
        await account.OpenPreferencesAsync();
        await ExpectDefaultPreferencesAsync(account);

        await Step(2, "Click \"Comfortable\", \"YAML\" twice and pick the date format \"d mmm yyyy\"");
        await account.SelectPreferenceTabAsync(account.RowDensityTab(model.RowDensity));
        await account.SelectPreferenceTabAsync(account.DocumentFormatTab(model.DocumentFormat));
        await account.SelectPreferenceTabAsync(account.AnnotationEditingTab(model.AnnotationEditing));
        await account.PreferredDateFormat.SelectAsync(model.DateFormat);

        await Step(3, "Fill \"Execution name\" with \"Run\" in \"Annotation types\"");
        var types = account.PersonalTypes;
        await types.SetNameAsync(model.TypeCode, model.TypeName);
        await Expect(account.ResetTypesButton).ToBeEnabledAsync();

        await Step(4, "Reload Account");
        await account.OpenPreferencesAsync();
        await Expect(account.RowDensityTab(model.RowDensity)).ToHaveAttributeAsync("aria-selected", "true");
        await Expect(account.DocumentFormatTab(model.DocumentFormat)).ToHaveAttributeAsync("aria-selected", "true");
        await Expect(account.AnnotationEditingTab(model.AnnotationEditing)).ToHaveAttributeAsync("aria-selected", "true");
        await account.PreferredDateFormat.ExpectFormatAsync(model.DateFormat);
        await Expect(types.Name(model.TypeCode)).ToHaveValueAsync(model.TypeName);
        await Expect(types.Preview(model.TypeCode)).ToHaveTextAsync(model.TypeName);
        await account.ExpectStoredPreferenceAsync(model.RowDensity.ToLowerInvariant(), "density");
        await account.ExpectStoredPreferenceAsync(model.DocumentFormat.ToLowerInvariant(), "editorFormat");
        await account.ExpectStoredPreferenceAsync(model.AnnotationEditing.ToLowerInvariant(), "annotationMode");
        await account.ExpectStoredPreferenceAsync(model.DateFormat, "dateFormat");
        await account.ExpectStoredPreferenceAsync(model.TypeName, "types", model.TypeCode, "label");

        await Step(5, "Click \"Reset preferences\"");
        await account.ResetPreferencesButton.ClickAsync();
        await ExpectDefaultPreferencesAsync(account);
        await Expect(types.Name(model.TypeCode)).ToHaveValueAsync(string.Empty);
    }

    // SET-PRF-02: A personal date format in Preferences wins over the project's.
    // In a disposable project with the saved date format dd.mm.yyyy, a key value's "Updated" reads dd.mm.yyyy; the
    // personal mm/dd/yyyy shows the same instant as mm/dd/yyyy and Settings say so (the note with "Open Preferences"),
    // while the project's format stays; back to "Project default", the note is gone and dd.mm.yyyy applies again. The
    // key value and the two formats come from the JSON model (SettingsPreferencesTests.json).
    [Test]
    [MethodDataSource(nameof(PersonalDateFormats))]
    [TestCase(124)]
    [UserRole(Role.Owner)]
    [DisposableProject]
    public async Task Preferences_PersonalDateFormat_WinsOverProject(PersonalDateFormatModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("key", PlatformData.KeyValueKey());
        var project = await CreateDisposableProjectAsync();
        Placeholders.Set("value", PlatformData.Slug("value"));
        var model = Fill(declared);
        var key = model.Pair.Key;

        await Step(1, "Create the key value, save the project's date format \"dd.mm.yyyy\" and open the key");
        var keyValues = new KeyValuesPage(App, project);
        await keyValues.OpenAsync();
        await keyValues.CreateAsync(key, model.Pair.Value);
        var updated = keyValues.DetailValue(key, "Updated");
        await Expect(updated).ToHaveTextAsync(DateFormatSelect.IsoDateTime());
        var shown = await updated.InnerTextAsync();

        var settings = new ProjectSettingsPage(App, project);
        await settings.OpenAsync();
        await settings.DateFormat.SelectAsync(model.ProjectFormat);
        await settings.SaveSettingsAsync();
        await App.GotoAsync(project.KeyValue(key));
        await Expect(updated).ToHaveTextAsync(DateFormatSelect.ReformatIsoDateTime(shown, model.ProjectFormat));

        await Step(2, "Pick \"mm/dd/yyyy\" in \"Date format\" on Account");
        var account = new AccountPage(App, project);
        await account.OpenPreferencesAsync();
        await Expect(account.PreferredDateFormat.Combobox).ToHaveTextAsync(DateFormatSelect.ProjectDefault);
        await account.PreferredDateFormat.SelectAsync(model.PersonalFormat);

        await Step(3, "Open Settings");
        await settings.OpenAsync();
        await Expect(settings.PersonalDateFormatNote(model.PersonalFormat)).ToBeVisibleAsync();
        await Expect(settings.DatesPreferencesLink).ToHaveAttributeAsync("href", AccountLink());
        await settings.WaitForEditableSettingsAsync();
        await settings.DateFormat.ExpectFormatAsync(model.ProjectFormat);

        await Step(4, "Open the key's detail");
        await App.GotoAsync(project.KeyValue(key));
        await Expect(updated).ToHaveTextAsync(DateFormatSelect.ReformatIsoDateTime(shown, model.PersonalFormat));

        await Step(5, "Pick \"Project default\" on Account");
        await account.OpenPreferencesAsync();
        await account.PreferredDateFormat.SelectProjectDefaultAsync();

        await Step(6, "Open Settings, then the key's detail");
        await settings.OpenAsync();
        await settings.WaitForEditableSettingsAsync();
        await settings.DateFormat.ExpectFormatAsync(model.ProjectFormat);
        await Expect(settings.PersonalDateFormatNote(model.PersonalFormat)).ToHaveCountAsync(0);
        await App.GotoAsync(project.KeyValue(key));
        await Expect(updated).ToHaveTextAsync(DateFormatSelect.ReformatIsoDateTime(shown, model.ProjectFormat));
    }

    // SET-PRF-03: Personal type names in Preferences win over the project's on Templates and Annotations.
    // A disposable project names Execution Job and colors it red (saved with "Save project settings"); the personal name
    // Run wins on Templates and in New annotation's Type options, while the project's color stays (each field resolves
    // personal, then project, then built-in), and Settings point to Preferences; after "Reset types" Templates show Job
    // again. The type, its names and its color come from the JSON model (SettingsPreferencesTests.json).
    [Test]
    [MethodDataSource(nameof(PersonalTypeNames))]
    [TestCase(137)]
    [UserRole(Role.Owner)]
    [DisposableProject]
    public async Task Preferences_PersonalTypeName_WinsOverProject(PersonalTypeNameModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        var project = await CreateDisposableProjectAsync();

        await Step(1, "Name Execution \"Job\", pick \"Red\" and click \"Save project settings\"");
        var settings = new ProjectSettingsPage(App, project);
        await settings.OpenAsync();
        await settings.ProjectTypes.SetNameAsync(model.TypeCode, model.ProjectName);
        await settings.ProjectTypes.PickColorAsync(model.TypeCode, model.ProjectColor);
        await settings.SaveSettingsAsync();
        await App.ExpectTypeColorAsync(model.TypeCode, TypeColors.Picked(model.ProjectColor));

        await Step(2, "Fill \"Execution name\" with \"Run\" on Account");
        var account = new AccountPage(App, project);
        await account.OpenPreferencesAsync();
        await account.PersonalTypes.SetNameAsync(model.TypeCode, model.PersonalName);
        await Expect(account.ResetTypesButton).ToBeEnabledAsync();

        await Step(3, "Open Templates");
        var templates = new ModelingTemplatePage(App, project);
        await templates.OpenListAsync();
        await Expect(templates.ListRow(model.TypeCode).GetByText(model.PersonalName, new() { Exact = true })).ToBeVisibleAsync();
        await Expect(App.Page.GetByText(model.ProjectName, new() { Exact = true })).ToHaveCountAsync(0);
        await App.ExpectTypeColorAsync(model.TypeCode, TypeColors.Picked(model.ProjectColor));

        await Step(4, "Open Settings");
        await settings.OpenAsync();
        await Expect(settings.PersonalTypesNote).ToBeVisibleAsync();
        await Expect(settings.TypesPreferencesLink).ToHaveAttributeAsync("href", AccountLink());
        await Expect(settings.ProjectTypes.Name(model.TypeCode)).ToHaveValueAsync(model.ProjectName);

        await Step(5, "Open Annotations, click \"New\" and open \"Type*\"");

        // Nothing is created: the next page load closes the dialog without a request.
        var annotations = new AnnotationsPage(App, project);
        await annotations.OpenAsync();
        var dialog = await annotations.OpenNewAnnotationAsync();
        await dialog.TypeSelect.ClickAsync();
        await Expect(dialog.TypeOption(model.PersonalName)).ToHaveCountAsync(1);
        await Expect(dialog.TypeOption(TypeAppearanceEditor.BuiltInName(model.TypeCode))).ToHaveCountAsync(0);
        await Expect(dialog.TypeOption(model.ProjectName)).ToHaveCountAsync(0);

        await Step(6, "Click \"Reset types\" on Account, then open Templates");
        await account.OpenPreferencesAsync();
        await account.ResetTypesButton.ClickAsync();
        await Expect(account.ResetTypesButton).ToBeDisabledAsync();

        await templates.OpenListAsync();
        await Expect(templates.ListRow(model.TypeCode).GetByText(model.ProjectName, new() { Exact = true })).ToBeVisibleAsync();
    }

    // The defaults of a fresh browser: Compact, JSON, Form, "Project default", and no personal type.
    private static async Task ExpectDefaultPreferencesAsync(AccountPage account)
    {
        await Expect(account.RowDensityTab("Compact")).ToHaveAttributeAsync("aria-selected", "true");
        await Expect(account.DocumentFormatTab("JSON")).ToHaveAttributeAsync("aria-selected", "true");
        await Expect(account.AnnotationEditingTab("Form")).ToHaveAttributeAsync("aria-selected", "true");
        await Expect(account.PreferredDateFormat.Combobox).ToHaveTextAsync(DateFormatSelect.ProjectDefault);
        await Expect(account.ResetTypesButton).ToBeDisabledAsync();
    }

    // The link "Open Preferences" goes to /account.
    [GeneratedRegex("/account$")]
    private static partial Regex AccountLink();
}
