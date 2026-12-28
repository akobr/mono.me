using System.Text.RegularExpressions;
using _42.Platform.UI.Admin.Automation.Pages;
using _42.Testing.UI.Automation;
using _42.Testing.UI.Automation.Runtime.TUnit;
using static Microsoft.Playwright.Assertions;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Settings;

// Shared Settings: the project settings of Settings that the API keeps for everyone in the project (GET and PUT
// v1/{organization}/{project}/settings): the default time zone of new annotations, the project's date format, and the
// names, plurals, colors and icons of the seven annotation types with their resets. An Administrator or Owner changes
// them in one draft and saves it with "Save project settings" (the toast "Project settings saved"); the previews of the
// page show the draft, the rest of the app the saved settings. A saved setting stays for every later test and person,
// so each test saves them as an Owner in a disposable project and checks them after a reload; other tests rely on the
// target project's defaults (UTC, yyyy-mm-dd, the built-in type names).
[Area(Area.Settings)]
public sealed class SettingsSharedTests : PlatformTest
{
    // The model of Settings_DefaultTimeZone_NewAnnotationStartsInIt (JsonModels).
    public static IEnumerable<TestDataRow<DefaultTimeZoneModel>> DefaultTimeZones()
        => JsonModels.Read<DefaultTimeZoneModel>(typeof(SettingsSharedTests), nameof(Settings_DefaultTimeZone_NewAnnotationStartsInIt));

    // The model of Settings_DateFormat_ChangesShownDates (JsonModels).
    public static IEnumerable<TestDataRow<DateFormatModel>> DateFormats()
        => JsonModels.Read<DateFormatModel>(typeof(SettingsSharedTests), nameof(Settings_DateFormat_ChangesShownDates));

    // The model of Settings_CustomizeType_ShowsOnTemplates (JsonModels).
    public static IEnumerable<TestDataRow<TypeAppearanceModel>> TypeAppearances()
        => JsonModels.Read<TypeAppearanceModel>(typeof(SettingsSharedTests), nameof(Settings_CustomizeType_ShowsOnTemplates));

    // The model of Settings_ResetTypes_RestoresBuiltInNames (JsonModels).
    public static IEnumerable<TestDataRow<TypeResetModel>> TypeResets()
        => JsonModels.Read<TypeResetModel>(typeof(SettingsSharedTests), nameof(Settings_ResetTypes_RestoresBuiltInNames));

    // SET-BRW-01: The project's default time zone is saved for everyone, and new annotations start and are saved in it.
    // In a disposable project the default time zone starts as UTC; Asia/Tokyo, picked through the search, changes the
    // draft only ("Unsaved changes", no toast) until "Save project settings", and is there after a reload. New annotation
    // starts in it, and the subject it creates is saved in it: its detail shows Asia/Tokyo, not the browser's zone (the
    // former ANN-NEW-03). The zone and the subject come from the JSON model (SettingsSharedTests.json).
    [Test]
    [MethodDataSource(nameof(DefaultTimeZones))]
    [TestCase(65)]
    [UserRole(Role.Owner)]
    [DisposableProject]
    public async Task Settings_DefaultTimeZone_NewAnnotationStartsInIt(DefaultTimeZoneModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("s", PlatformData.AnnotationPart());
        var model = Fill(declared);
        var (timeZone, subject) = (model.TimeZone, model.Annotation);
        var project = await CreateDisposableProjectAsync();

        await Step(1, "Open the new project's Settings");
        var settings = new ProjectSettingsPage(App, project);
        await settings.OpenAsync();
        await settings.WaitForEditableSettingsAsync();
        var zone = settings.DefaultTimeZone;
        await Expect(zone.Button).ToHaveTextAsync("UTC");
        await Expect(settings.DefaultTimeZoneHelp).ToBeVisibleAsync();
        await Expect(settings.SaveSettingsButton).ToBeDisabledAsync();

        await Step(2, "Pick \"Asia/Tokyo\" in \"Default time zone\"");
        await zone.Button.ClickAsync();
        await zone.Search.FillAsync(model.Search);
        await Expect(zone.Option(timeZone)).ToHaveAccessibleNameAsync(ZoneOption(timeZone));
        await zone.Option(timeZone).ClickAsync();
        await Expect(zone.Button).ToContainTextAsync(timeZone);
        await Expect(settings.UnsavedSettingsNote).ToBeVisibleAsync();
        await Expect(App.ShownToasts).ToHaveCountAsync(0);

        await Step(3, "Click \"Save project settings\"");
        await settings.SaveSettingsAsync();
        await Expect(settings.UnsavedSettingsNote).ToHaveCountAsync(0);

        await Step(4, "Reload Settings");
        await settings.ReloadAsync();
        await settings.WaitForEditableSettingsAsync();
        await Expect(zone.Button).ToContainTextAsync(timeZone);
        await Expect(settings.SaveSettingsButton).ToBeDisabledAsync();

        await Step(5, "Open Annotations and click \"New\"");
        var annotations = new AnnotationsPage(App, project);
        await annotations.OpenAsync();
        var dialog = await annotations.OpenNewAnnotationAsync();
        await Expect(dialog.TimeZone.Button).ToContainTextAsync(timeZone);
        await Expect(dialog.TimeZone.Button).ToHaveAccessibleDescriptionAsync("Default from the project settings.");

        await Step(6, "Pick \"Subject\", fill \"Name*\" and click \"Create\"");
        await dialog.CreateAsync(subject);
        await App.ExpectAtAsync(project.Annotation(subject));

        await Step(7, "Look at the detail's \"Time zone\"");
        var detail = new AnnotationDetail(App, project);
        await Expect(detail.FormTimeZone.Button).ToContainTextAsync(timeZone);
        await Expect(detail.FormTimeZone.Button).ToHaveAccessibleDescriptionAsync("Dates are entered and shown in this zone.");
    }

    // SET-BRW-02: The project's date format changes how dates are shown.
    // In a disposable project a new key value's "Updated" reads yyyy-mm-dd at first; the project's date format
    // dd.mm.yyyy (its item names today's date in the format), saved with "Save project settings", shows the same instant
    // as dd.mm.yyyy in the key's detail, and is there after a reload. The key value and the format come from the JSON
    // model (SettingsSharedTests.json).
    [Test]
    [MethodDataSource(nameof(DateFormats))]
    [TestCase(78)]
    [UserRole(Role.Owner)]
    [DisposableProject]
    public async Task Settings_DateFormat_ChangesShownDates(DateFormatModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("key", PlatformData.KeyValueKey());
        var project = await CreateDisposableProjectAsync();
        Placeholders.Set("value", PlatformData.Slug("value"));
        var model = Fill(declared);
        var key = model.Pair.Key;

        await Step(1, "Create the key value in the Values store");
        var keyValues = new KeyValuesPage(App, project);
        await keyValues.OpenAsync();
        await keyValues.CreateAsync(key, model.Pair.Value);
        var updated = keyValues.DetailValue(key, "Updated");
        await Expect(updated).ToHaveTextAsync(DateFormatSelect.IsoDateTime());
        var shown = await updated.InnerTextAsync();

        await Step(2, "Open Settings and look at \"Date format\"");
        var settings = new ProjectSettingsPage(App, project);
        await settings.OpenAsync();
        await settings.WaitForEditableSettingsAsync();
        await settings.DateFormat.ExpectFormatAsync(DateFormatSelect.IsoFormat);
        await Expect(settings.DateFormatHelp).ToBeVisibleAsync();

        await Step(3, "Pick \"dd.mm.yyyy\" in \"Date format\"");
        await settings.DateFormat.SelectAsync(model.ProjectFormat);
        await Expect(App.ShownToasts).ToHaveCountAsync(0);

        await Step(4, "Click \"Save project settings\"");
        await settings.SaveSettingsAsync();

        await Step(5, "Open the key value's detail again");
        await App.GotoAsync(project.KeyValue(key));
        await Expect(updated).ToHaveTextAsync(DateFormatSelect.ReformatIsoDateTime(shown, model.ProjectFormat));

        await Step(6, "Reload Settings");
        await settings.OpenAsync();
        await settings.WaitForEditableSettingsAsync();
        await settings.DateFormat.ExpectFormatAsync(model.ProjectFormat);
        await Expect(settings.SaveSettingsButton).ToBeDisabledAsync();
    }

    // SET-BRW-03: The project renames, recolors and re-icons an annotation type for everyone.
    // In a disposable project Execution is renamed to Job (its plural's placeholder becomes Jobs), colored red and given
    // the rocket icon: the preview follows at once, the CSS variable --st-exe once "Save project settings" saved the
    // draft; everything is there after a reload, and Modeling's Templates shows Job instead of Execution. The type and
    // its new appearance come from the JSON model (SettingsSharedTests.json).
    [Test]
    [MethodDataSource(nameof(TypeAppearances))]
    [TestCase(88)]
    [UserRole(Role.Owner)]
    [DisposableProject]
    public async Task Settings_CustomizeType_ShowsOnTemplates(TypeAppearanceModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        var project = await CreateDisposableProjectAsync();

        await Step(1, "Open Settings, card \"Annotation types\"");
        var settings = new ProjectSettingsPage(App, project);
        await settings.OpenAsync();
        await settings.WaitForEditableSettingsAsync();
        var types = settings.ProjectTypes;
        await Expect(types.Preview(model.TypeCode)).ToHaveTextAsync(TypeAppearanceEditor.BuiltInName(model.TypeCode));
        await App.ExpectTypeColorAsync(model.TypeCode, TypeColors.BuiltIn(model.TypeCode));

        await Step(2, "Fill \"Execution name\" with \"Job\"");
        await types.SetNameAsync(model.TypeCode, model.Name);
        await Expect(types.Plural(model.TypeCode)).ToHaveAttributeAsync("placeholder", "Jobs");
        await Expect(types.Reset(model.TypeCode)).ToBeVisibleAsync();

        await Step(3, "Pick \"Red\" in \"Execution color\"");
        await types.PickColorAsync(model.TypeCode, model.Color);

        await Step(4, "Pick \"Rocket\" in \"Execution icon\"");
        await types.PickIconAsync(model.TypeCode, model.Icon);
        await Expect(settings.UnsavedSettingsNote).ToBeVisibleAsync();

        // The rest of the app keeps the saved settings until Save.
        await App.ExpectTypeColorAsync(model.TypeCode, TypeColors.BuiltIn(model.TypeCode));

        await Step(5, "Click \"Save project settings\"");
        await settings.SaveSettingsAsync();
        await App.ExpectTypeColorAsync(model.TypeCode, TypeColors.Picked(model.Color));

        await Step(6, "Reload Settings");
        await settings.ReloadAsync();
        await settings.WaitForEditableSettingsAsync();
        await Expect(types.Name(model.TypeCode)).ToHaveValueAsync(model.Name);
        await Expect(types.Preview(model.TypeCode)).ToHaveTextAsync(model.Name);
        await Expect(types.Icon(model.TypeCode)).ToHaveTextAsync(model.Icon);
        await App.ExpectTypeColorAsync(model.TypeCode, TypeColors.Picked(model.Color));

        await Step(7, "Open Templates");
        var templates = new ModelingTemplatePage(App, project);
        await templates.OpenListAsync();
        await Expect(templates.ListRow(model.TypeCode).GetByText(model.Name, new() { Exact = true })).ToBeVisibleAsync();
        await Expect(App.Page.GetByText(TypeAppearanceEditor.BuiltInName(model.TypeCode), new() { Exact = true })).ToHaveCountAsync(0);
    }

    // SET-BRW-04: A type's plural needs a name, and one type or all types can be reset.
    // In a disposable project: the plural is disabled until the type has a name of its own (then its placeholder is the
    // name's plural); a name keeps at most 40 characters; the saved name, plural and color are there after a reload.
    // "Reset <Type>" takes back one type and "Reset to built-in" all of them in the draft; once saved, the built-in names
    // and colors are back, also after a reload. The types, their names, the color and the length of the long name come
    // from the JSON model (SettingsSharedTests.json).
    [Test]
    [MethodDataSource(nameof(TypeResets))]
    [TestCase(108)]
    [UserRole(Role.Owner)]
    [DisposableProject]
    public async Task Settings_ResetTypes_RestoresBuiltInNames(TypeResetModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        var (subject, unit) = (model.RenamedType, model.RecoloredType);
        var project = await CreateDisposableProjectAsync();

        await Step(1, "Open Settings, card \"Annotation types\"");
        var settings = new ProjectSettingsPage(App, project);
        await settings.OpenAsync();
        await settings.WaitForEditableSettingsAsync();
        var types = settings.ProjectTypes;
        await Expect(types.Plural(subject)).ToBeDisabledAsync();
        await Expect(types.Plural(subject)).ToHaveAttributeAsync("title", "Set a name first");
        await Expect(settings.ResetToBuiltInButton).ToBeDisabledAsync();

        await Step(2, "Fill \"Subject name\" with \"Batch\"");
        await types.SetNameAsync(subject, model.Name);
        await Expect(types.Plural(subject)).ToBeEnabledAsync();
        await Expect(types.Plural(subject)).ToHaveAttributeAsync("placeholder", "Batches");
        await Expect(types.Reset(subject)).ToBeVisibleAsync();
        await Expect(settings.ResetToBuiltInButton).ToBeEnabledAsync();

        await Step(3, "Fill \"Subject plural\" with \"Batch runs\" and pick \"Gray\" in \"Unit color\"");
        await types.SetPluralAsync(subject, model.Plural);
        await types.PickColorAsync(unit, model.Color);
        await Expect(types.Preview(subject)).ToHaveTextAsync(model.Name);
        await Expect(types.Reset(unit)).ToBeVisibleAsync();

        await Step(4, "Type 45 characters into \"Unit name\"");

        // Typed key by key, so the field's maxlength applies as it does for a person.
        var longName = PlatformData.UnspacedName(model.NameLength);
        var keptName = longName[..TypeAppearanceEditor.MaxNameLength];
        await types.Name(unit).PressSequentiallyAsync(longName);
        await types.Name(unit).PressAsync("Tab");
        await Expect(types.Name(unit)).ToHaveValueAsync(keptName);
        await Expect(types.Preview(unit)).ToHaveTextAsync(keptName);

        await Step(5, "Click \"Save project settings\"");
        await settings.SaveSettingsAsync();
        await App.ExpectTypeColorAsync(unit, TypeColors.Picked(model.Color));

        await Step(6, "Reload Settings");
        await settings.ReloadAsync();
        await settings.WaitForEditableSettingsAsync();
        await Expect(types.Name(subject)).ToHaveValueAsync(model.Name);
        await Expect(types.Plural(subject)).ToHaveValueAsync(model.Plural);
        await Expect(types.Name(unit)).ToHaveValueAsync(keptName);
        await App.ExpectTypeColorAsync(unit, TypeColors.Picked(model.Color));

        await Step(7, "Click \"Reset Subject\"");
        await types.Reset(subject).ClickAsync();
        await Expect(types.Preview(subject)).ToHaveTextAsync(TypeAppearanceEditor.BuiltInName(subject));
        await Expect(types.Plural(subject)).ToHaveValueAsync(string.Empty);
        await Expect(types.Plural(subject)).ToBeDisabledAsync();
        await Expect(types.Reset(unit)).ToBeVisibleAsync();

        await Step(8, "Click \"Reset to built-in\"");
        await settings.ResetToBuiltInButton.ClickAsync();
        await ExpectBuiltInNamesAsync(types);
        await Expect(settings.ResetToBuiltInButton).ToBeDisabledAsync();

        await Step(9, "Click \"Save project settings\"");
        await settings.SaveSettingsAsync();
        await App.ExpectTypeColorAsync(unit, TypeColors.BuiltIn(unit));

        await Step(10, "Reload Settings");
        await settings.ReloadAsync();
        await settings.WaitForEditableSettingsAsync();
        await ExpectBuiltInNamesAsync(types);
        await Expect(types.Name(unit)).ToHaveValueAsync(string.Empty);
        await Expect(settings.ResetToBuiltInButton).ToBeDisabledAsync();
        await Expect(settings.SaveSettingsButton).ToBeDisabledAsync();
        await App.ExpectTypeColorAsync(unit, TypeColors.BuiltIn(unit));
    }

    // Every preview shows the built-in name of its type.
    private static async Task ExpectBuiltInNamesAsync(TypeAppearanceEditor types)
    {
        foreach (var code in TypeAppearanceEditor.Codes)
        {
            await Expect(types.Preview(code)).ToHaveTextAsync(TypeAppearanceEditor.BuiltInName(code));
        }
    }

    // "<zone> GMT+9": the zone and its offset (Japan has no daylight saving time). Playwright writes the regex into its
    // selector between slashes, so the zone's '/' is escaped too.
    private static Regex ZoneOption(string zone)
    {
        return new Regex($@"^{Regex.Escape(zone).Replace("/", @"\/", StringComparison.Ordinal)}\s*GMT\+9$");
    }
}
