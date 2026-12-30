using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using _42.Platform.UI.Admin.Automation.Data;
using _42.Platform.UI.Admin.Automation.Pages;
using _42.Platform.UI.Admin.Automation.Steps;
using _42.Testing.UI.Automation;
using _42.Testing.UI.Automation.Runtime.TUnit;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Configurations;

// Schema and Form: how a configuration follows its schema. Each test gives its own new annotation an annotation schema
// in Modeling (it applies to that annotation only, so nothing project-wide changes) before its configuration exists,
// and opens the configuration with a page load afterwards (the app keeps a combined schema for 5 minutes). A deployed
// target's Responsibility or Unit type schema could add a layer or fields, so the tests find fields by their JSON
// Pointer and layers by their label, never by counts.
[Area(Area.Configurations)]
public sealed partial class ConfigurationSchemaFormTests : PlatformTest
{
    // The model of Configurations_SchemaForm_SavesValue (JsonModels).
    public static IEnumerable<TestDataRow<SchemaConfigurationModel>> FormValues()
        => JsonModels.Read<SchemaConfigurationModel>(typeof(ConfigurationSchemaFormTests), nameof(Configurations_SchemaForm_SavesValue));

    // The model of Configurations_SchemaViolation_SaveAnywayStoresIt (JsonModels).
    public static IEnumerable<TestDataRow<SchemaConfigurationModel>> SchemaViolations()
        => JsonModels.Read<SchemaConfigurationModel>(typeof(ConfigurationSchemaFormTests), nameof(Configurations_SchemaViolation_SaveAnywayStoresIt));

    // The model of Configurations_InheritedValue_OverrideAndReset (JsonModels).
    public static IEnumerable<TestDataRow<InheritedValueModel>> InheritedValues()
        => JsonModels.Read<InheritedValueModel>(typeof(ConfigurationSchemaFormTests), nameof(Configurations_InheritedValue_OverrideAndReset));

    // The model of Configurations_FormListsAndMaps_SaveNestedValues (JsonModels).
    public static IEnumerable<TestDataRow<SchemaConfigurationModel>> NestedValues()
        => JsonModels.Read<SchemaConfigurationModel>(typeof(ConfigurationSchemaFormTests), nameof(Configurations_FormListsAndMaps_SaveNestedValues));

    // CFG-SCH-01: The form follows the annotation's schema, and the Schema tab lists it.
    // With an annotation schema the Edit tab opens in Form mode: a required, still empty "Retries *" makes "The form has
    // errors.", a number and a switch count as changes and save as v2, JSON shows the values, and the Schema tab lists
    // the Annotation layer (v1, a link to its schema in Modeling) with the combined schema. The schema and the values
    // come from the JSON model (ConfigurationSchemaFormTests.json).
    [Test]
    [MethodDataSource(nameof(FormValues))]
    [TestCase(159)]
    [UserRole(Role.Editor)]
    public async Task Configurations_SchemaForm_SavesValue(SchemaConfigurationModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("key", PlatformData.AnnotationKey(PlatformData.Responsibility));
        var model = Fill(declared);
        var key = model.Annotation;
        await ConfigurationSteps.BulkCreateAsync(App, Routes, key);
        await ConfigurationSteps.CreateAnnotationSchemaAsync(App, Routes, key, model.Schema.ToJsonString());

        var configuration = new ConfigurationDetail(App, Routes);
        await Step(1, "Open the key's configuration and click \"Create empty\"");
        await configuration.OpenAsync(key);
        await configuration.CreateEmptyAsync();
        await Expect(App.Toast("Configuration created")).ToBeVisibleAsync();
        await Expect(configuration.FormMode).ToBeCheckedAsync();
        await Expect(configuration.JsonMode).ToBeVisibleAsync();
        await Expect(configuration.YamlMode).ToBeVisibleAsync();
        var form = configuration.Form;
        await Expect(form.Label("/retries")).ToHaveTextAsync($"{TitleOf(model.Schema, "retries")} *");
        await Expect(form.Label("/enabled")).ToHaveTextAsync(TitleOf(model.Schema, "enabled"));
        await Expect(configuration.FormErrors).ToBeVisibleAsync();

        await Step(2, "Enter 4 in \"Retries\" and leave the field");
        var retries = form.NumberInput("/retries");
        await form.FillAsync(retries, model.Document["retries"]!.ToString());
        await Expect(configuration.Changes(1)).ToBeVisibleAsync();
        await Expect(configuration.FormErrors).ToHaveCountAsync(0);

        await Step(3, "Switch \"Enabled\" on");
        await form.Switch("/enabled").ClickAsync();
        await Expect(form.Switch("/enabled")).ToBeCheckedAsync();
        await Expect(configuration.Changes(2)).ToBeVisibleAsync();

        await Step(4, "Press Ctrl/Cmd+S");
        await configuration.SaveWithShortcutAsync(retries, 2);

        await Step(5, "Click \"JSON\"");
        await configuration.JsonMode.ClickAsync();
        await Expect(configuration.Editor).ToContainTextAsync(ConfigurationText.Member(model.Document, "retries"));
        await Expect(configuration.Editor).ToContainTextAsync(ConfigurationText.Member(model.Document, "enabled"));

        await Step(6, "Click the tab \"Schema\"");
        await configuration.OpenTabAsync("Schema");
        var schema = configuration.CombinedSchema;
        await Expect(schema.AppliedSchemasHeading).ToBeVisibleAsync();
        await Expect(schema.LayerText(key, "Annotation")).ToBeVisibleAsync();
        await Expect(schema.LayerLink(key)).ToHaveAttributeAsync("href", AppRoutes.HrefEndingWith(Routes.AnnotationSchema(key)));
        await Expect(schema.LayerText(key, "v1")).ToBeVisibleAsync();
        await Expect(schema.Combined.Content).ToContainTextAsync("retries");
    }

    // CFG-SCH-02: A schema violation lists the errors, and Save anyway stores the document.
    // A value over the schema's maximum is refused by the API (409): the alert lists /retries and nothing is saved.
    // Save anyway asks first (Cancel keeps the alert and v1), then stores the document as v2. The schema and the document
    // come from the JSON model (ConfigurationSchemaFormTests.json).
    [Test]
    [MethodDataSource(nameof(SchemaViolations))]
    [TestCase(169)]
    [UserRole(Role.Editor)]
    public async Task Configurations_SchemaViolation_SaveAnywayStoresIt(SchemaConfigurationModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("key", PlatformData.AnnotationKey(PlatformData.Responsibility));
        var model = Fill(declared);
        await ConfigurationSteps.BulkCreateAsync(App, Routes, model.Annotation);
        await ConfigurationSteps.CreateAnnotationSchemaAsync(App, Routes, model.Annotation, model.Schema.ToJsonString());

        var configuration = new ConfigurationDetail(App, Routes);
        await configuration.OpenAsync(model.Annotation);
        await configuration.CreateEmptyAsync();
        await Expect(App.Toast("Configuration created")).ToBeVisibleAsync();

        await Step(1, "Click \"JSON\" and replace the text with a value over the maximum");
        await configuration.SetDocumentAsync(ConfigurationText.OneLine(model.Document));
        await Expect(configuration.Changes(1)).ToBeVisibleAsync();
        await Expect(configuration.SaveButton).ToBeEnabledAsync();

        await Step(2, "Press Ctrl/Cmd+S");
        await Because("the toast \"Configuration created\" is closed");
        await App.ExpectToastsGoneAsync();
        await configuration.Document.PressSaveAsync();
        await Expect(configuration.SchemaErrors).ToBeVisibleAsync();
        await Expect(configuration.SchemaErrors.GetByText("/retries", new() { Exact = true })).ToBeVisibleAsync();
        await Because("no toast says that the configuration was saved");
        await App.ExpectNoToastAsync();
        await Expect(configuration.Changes(1)).ToBeVisibleAsync();

        await Step(3, "Click \"Save anyway\" in the alert");
        var confirmation = configuration.SaveAnywayDialog;
        await configuration.SaveAnywayButton.ClickAsync();
        await confirmation.ExpectOpenAsync();
        await Expect(confirmation.Description).ToHaveTextAsync(OneViolation());

        await Step(4, "Click \"Cancel\"");
        await confirmation.CancelAsync();
        await Expect(configuration.SchemaErrors).ToBeVisibleAsync();
        await Expect(configuration.VersionBadge(1)).ToBeVisibleAsync();

        await Step(5, "Click \"Save anyway\" in the alert, then in the dialog");
        await configuration.SaveAnywayButton.ClickAsync();
        await confirmation.ConfirmAsync("Save anyway");
        await Expect(App.Toast("Configuration saved (v2)")).ToBeVisibleAsync();
        await Expect(configuration.SchemaErrors).ToHaveCountAsync(0);
        await Expect(configuration.ChangeCounter).ToHaveCountAsync(0);
    }

    // CFG-SCH-03: An inherited value shows as a placeholder, with Override and Reset to inherited.
    // A unit inherits retries 2 from its responsibility: the unit's form shows it as the placeholder with the badge
    // "inherited". Override copies it into the draft, Reset to inherited drops it again, and once the override is saved
    // the value is the unit's own (no badge, Override or Reset to inherited any more). The inherited document and the
    // unit's schema come from the JSON model (ConfigurationSchemaFormTests.json).
    [Test]
    [MethodDataSource(nameof(InheritedValues))]
    [TestCase(174)]
    [UserRole(Role.Editor)]
    public async Task Configurations_InheritedValue_OverrideAndReset(InheritedValueModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("r", PlatformData.AnnotationPart());
        Placeholders.Set("u", PlatformData.AnnotationPart());
        var model = Fill(declared);
        var unit = model.Unit;
        var inherited = model.Responsibility.Document["retries"]!.ToString();
        await ConfigurationSteps.BulkCreateAsync(App, Routes, unit);

        var configuration = new ConfigurationDetail(App, Routes);
        await configuration.OpenAsync(model.Responsibility.Annotation);
        await ConfigurationSteps.StoreVersionsAsync(App, configuration, ConfigurationText.OneLine(model.Responsibility.Document));
        await ConfigurationSteps.CreateAnnotationSchemaAsync(App, Routes, unit, model.Schema.ToJsonString());

        await Step(1, "Open the unit's configuration");
        await configuration.OpenAsync(unit);
        await configuration.CreateEmptyAsync();
        await Expect(App.Toast("Configuration created")).ToBeVisibleAsync();
        await Expect(configuration.FormMode).ToBeCheckedAsync();

        var form = configuration.Form;
        var retries = form.NumberInput("/retries");
        await Expect(form.InheritedBadge("/retries")).ToBeVisibleAsync();
        await Expect(retries).ToHaveAttributeAsync("placeholder", inherited);
        await Expect(form.OverrideButton("/retries")).ToBeVisibleAsync();

        await Step(2, "Click \"Override\"");
        await form.OverrideButton("/retries").ClickAsync();
        await Expect(retries).ToHaveValueAsync(inherited);
        await Expect(form.ResetToInheritedButton("/retries")).ToBeVisibleAsync();
        await Expect(form.InheritedBadge("/retries")).ToHaveCountAsync(0);
        await Expect(configuration.Changes(1)).ToBeVisibleAsync();

        await Step(3, "Click \"Reset to inherited\"");
        await form.ResetToInheritedButton("/retries").ClickAsync();
        await Expect(form.InheritedBadge("/retries")).ToBeVisibleAsync();
        await Expect(form.OverrideButton("/retries")).ToBeVisibleAsync();
        await Expect(retries).ToHaveValueAsync(string.Empty);
        await Expect(retries).ToHaveAttributeAsync("placeholder", inherited);
        await Expect(configuration.ChangeCounter).ToHaveCountAsync(0);

        await Step(4, "Click \"Override\" and press Ctrl/Cmd+S");
        await form.OverrideButton("/retries").ClickAsync();
        await configuration.SaveWithShortcutAsync(retries, 2);
        await Expect(form.InheritedBadge("/retries")).ToHaveCountAsync(0);
        await Expect(form.OverrideButton("/retries")).ToHaveCountAsync(0);
        await Expect(form.ResetToInheritedButton("/retries")).ToHaveCountAsync(0);

        await Step(5, "Click \"JSON\"");
        await configuration.JsonMode.ClickAsync();
        await Expect(configuration.Editor).ToContainTextAsync(ConfigurationText.Member(model.Responsibility.Document, "retries"));
    }

    // CFG-SCH-04: Lists and maps of the form add nested values.
    // An array of objects gets a card per item (titled "Item 1", then by its first text, "gold") and a map a row per
    // key (x-run); each new container is one change, both save as v2, and JSON shows the nested values. The schema and the
    // values come from the JSON model (ConfigurationSchemaFormTests.json).
    [Test]
    [MethodDataSource(nameof(NestedValues))]
    [TestCase(185)]
    [UserRole(Role.Editor)]
    public async Task Configurations_FormListsAndMaps_SaveNestedValues(SchemaConfigurationModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("key", PlatformData.AnnotationKey(PlatformData.Responsibility));
        var model = Fill(declared);
        var key = model.Annotation;

        // The schema of the list's items, the one item, and the one key of the map with its value.
        var tierSchema = model.Schema["properties"]!["tiers"]!["items"]!;
        var tier = model.Document["tiers"]![0]!.AsObject();
        var tierName = tier["name"]!.GetValue<string>();
        var headers = model.Document["headers"]!.AsObject();
        var header = headers.Single().Key;
        await ConfigurationSteps.BulkCreateAsync(App, Routes, key);
        await ConfigurationSteps.CreateAnnotationSchemaAsync(App, Routes, key, model.Schema.ToJsonString());

        var configuration = new ConfigurationDetail(App, Routes);
        await Step(1, "Open the configuration");
        await configuration.OpenAsync(key);
        await configuration.CreateEmptyAsync();
        await Expect(App.Toast("Configuration created")).ToBeVisibleAsync();
        await Expect(configuration.FormMode).ToBeCheckedAsync();

        var form = configuration.Form;
        await Expect(form.Label("/tiers")).ToHaveTextAsync(TitleOf(model.Schema, "tiers"));
        await Expect(form.Button("/tiers", "Add item")).ToBeVisibleAsync();
        await Expect(form.Label("/headers")).ToHaveTextAsync(TitleOf(model.Schema, "headers"));
        var newKey = form.Field("/headers").GetByPlaceholder("New key", new() { Exact = true });
        await Expect(newKey).ToBeVisibleAsync();
        await Expect(form.Button("/headers", "Add")).ToBeDisabledAsync();

        await Step(2, "Click \"Add item\"");
        await form.Button("/tiers", "Add item").ClickAsync();
        await Expect(form.Button("/tiers", "Item 1")).ToBeVisibleAsync();
        await Expect(form.Label("/tiers/0/name")).ToHaveTextAsync(TitleOf(tierSchema, "name"));
        await Expect(form.Label("/tiers/0/limit")).ToHaveTextAsync(TitleOf(tierSchema, "limit"));
        await Expect(form.Button("/tiers", "Move up")).ToBeVisibleAsync();
        await Expect(form.Button("/tiers", "Move down")).ToBeVisibleAsync();
        await Expect(form.Button("/tiers", "Remove")).ToBeVisibleAsync();

        await Step(3, "Type gold into \"Name\" and leave the field");
        await form.FillAsync(form.TextInput("/tiers/0/name"), tierName);
        await Expect(form.Button("/tiers", tierName)).ToBeVisibleAsync();
        await Expect(configuration.Changes(1)).ToBeVisibleAsync();

        await Step(4, "Type x-run into \"New key\" and click \"Add\"");
        await newKey.FillAsync(header);
        await form.Button("/headers", "Add").ClickAsync();
        await Expect(form.Field("/headers").GetByRole(AriaRole.Textbox, new() { Name = "Key", Exact = true })).ToHaveValueAsync(header);
        await Expect(form.Field($"/headers/{header}")).ToBeVisibleAsync();
        await Expect(form.Button("/headers", $"Remove {header}")).ToBeVisibleAsync();
        await Expect(configuration.Changes(2)).ToBeVisibleAsync();

        await Step(5, "Type the value of x-run and press Ctrl/Cmd+S");
        var value = form.TextInput($"/headers/{header}");
        await form.FillAsync(value, headers[header]!.GetValue<string>());
        await configuration.SaveWithShortcutAsync(value, 2);

        await Step(6, "Click \"JSON\"");
        await configuration.JsonMode.ClickAsync();
        await Expect(configuration.Editor).ToContainTextAsync(ConfigurationText.Member(tier, "name"));
        await Expect(configuration.Editor).ToContainTextAsync(ConfigurationText.Member(headers, header));
    }

    // The confirmation of Save anyway with the one violation of /retries; the message after the pointer is the
    // server's (a humanized NJsonSchema kind, "Number too big" on the mock).
    [GeneratedRegex(@"^The configuration will be stored with 1 schema violation\(s\): \/retries .+\.$")]
    private static partial Regex OneViolation();

    // The title of a property of the schema, the label of its field in the form.
    private static string TitleOf(JsonNode schema, string property)
    {
        return schema["properties"]![property]!["title"]!.GetValue<string>();
    }
}
