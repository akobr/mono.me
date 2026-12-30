using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using _42.Platform.UI.Admin.Automation.Data;
using _42.Platform.UI.Admin.Automation.Pages;
using _42.Testing.UI.Automation;
using _42.Testing.UI.Automation.Runtime.TUnit;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Annotations;

// Annotation Form: the Annotation tab of the detail, its fields and their limits, the status they drive, the JSON and
// YAML modes, labels, values, the unit fields and the guard of unsaved changes.
[Area(Area.Annotations)]
public sealed partial class AnnotationFormTests : PlatformTest
{
    // The model of AnnotationForm_TitleAndMarkdown_SaveAndPreviewSafely (JsonModels).
    public static IEnumerable<TestDataRow<AnnotationTextsModel>> MarkdownTexts()
        => JsonModels.Read<AnnotationTextsModel>(typeof(AnnotationFormTests), nameof(AnnotationForm_TitleAndMarkdown_SaveAndPreviewSafely));

    // The model of AnnotationForm_FieldLimits_BlockSave (JsonModels).
    public static IEnumerable<TestDataRow<AnnotationLimitsModel>> FieldLimits()
        => JsonModels.Read<AnnotationLimitsModel>(typeof(AnnotationFormTests), nameof(AnnotationForm_FieldLimits_BlockSave));

    // The model of AnnotationForm_DisabledAndDates_DriveStatus (JsonModels).
    public static IEnumerable<TestDataRow<AnnotationDatesModel>> Dates()
        => JsonModels.Read<AnnotationDatesModel>(typeof(AnnotationFormTests), nameof(AnnotationForm_DisabledAndDates_DriveStatus));

    // The model of AnnotationForm_JsonAndYaml_EditAndGuardKeyFields (JsonModels).
    public static IEnumerable<TestDataRow<AnnotationDocumentModel>> Documents()
        => JsonModels.Read<AnnotationDocumentModel>(typeof(AnnotationFormTests), nameof(AnnotationForm_JsonAndYaml_EditAndGuardKeyFields));

    // The model of AnnotationForm_Labels_CreateReuseAndFilter (JsonModels).
    public static IEnumerable<TestDataRow<AnnotationLabelModel>> SharedLabels()
        => JsonModels.Read<AnnotationLabelModel>(typeof(AnnotationFormTests), nameof(AnnotationForm_Labels_CreateReuseAndFilter));

    // The model of AnnotationForm_Values_TypedRowsAndDuplicates (JsonModels).
    public static IEnumerable<TestDataRow<AnnotationValuesModel>> ValueRows()
        => JsonModels.Read<AnnotationValuesModel>(typeof(AnnotationFormTests), nameof(AnnotationForm_Values_TypedRowsAndDuplicates));

    // The model of AnnotationForm_UnitFields_TypeDefinitionAndCronHint (JsonModels).
    public static IEnumerable<TestDataRow<UnitDefinitionModel>> UnitDefinitions()
        => JsonModels.Read<UnitDefinitionModel>(typeof(AnnotationFormTests), nameof(AnnotationForm_UnitFields_TypeDefinitionAndCronHint));

    // The model of AnnotationForm_UnsavedChanges_RevertKeepOrDiscard (JsonModels).
    public static IEnumerable<TestDataRow<AnnotationDraftModel>> Drafts()
        => JsonModels.Read<AnnotationDraftModel>(typeof(AnnotationFormTests), nameof(AnnotationForm_UnsavedChanges_RevertKeepOrDiscard));

    // ANN-FRM-01: Title and Markdown description save, and the preview is safe.
    // An empty description previews as "Nothing to preview."; a title and a Markdown description mark the form and the
    // document title as unsaved. The preview renders the heading and the list, shows raw HTML as text, drops the
    // javascript: link and opens the https link in a new tab. Ctrl+S saves both, which a fresh load of the detail shows
    // with the update in the stamps. The key, the title and the description come from the JSON model
    // (AnnotationFormTests.json).
    [Test]
    [MethodDataSource(nameof(MarkdownTexts))]
    [TestCase(181)]
    [UserRole(Role.Editor)]
    public async Task AnnotationForm_TitleAndMarkdown_SaveAndPreviewSafely(AnnotationTextsModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("s", PlatformData.AnnotationPart());
        Placeholders.Set("t", PlatformData.Title());
        var model = Fill(declared);
        var key = model.Key;
        var title = model.Title;
        var annotations = new AnnotationsPage(App, Routes);
        var detail = new AnnotationDetail(App, Routes);
        var form = new AnnotationForm(App);
        await annotations.OpenAsync();
        var user = await App.SignedInNameAsync();
        await annotations.BulkCreateAsync(key);

        await Step(1, "Open the subject and click \"Preview\" of \"Description\"");
        await detail.OpenFormAsync(key);

        await form.DescriptionTab("Preview").ClickAsync();
        await Expect(form.NothingToPreview).ToBeVisibleAsync();

        await Step(2, "Click \"Write\", fill \"Title\" and a Markdown \"Description\"");
        await form.DescriptionTab("Write").ClickAsync();
        await form.Title.FillAsync(title);
        await form.Description.FillAsync(model.Description);
        await Expect(form.UnsavedChanges).ToBeVisibleAsync();
        await Because("the browser tab's title marks the unsaved changes");
        await Expect(Page).ToHaveTitleAsync(DiscardChangesDialog.DirtyTitle());

        await Step(3, "Click \"Preview\"");
        await form.DescriptionTab("Preview").ClickAsync();
        var preview = form.DescriptionPreview;
        await Expect(preview.GetByRole(AriaRole.Heading, new() { Name = "Endpoints", Exact = true })).ToBeVisibleAsync();
        await Expect(preview.GetByRole(AriaRole.Listitem)).ToHaveTextAsync(["api", "web"]);
        await Expect(preview.GetByText("<b>bold</b>")).ToBeVisibleAsync();
        await Expect(preview.Locator("b")).ToHaveCountAsync(0);
        await Because("the javascript: link \"x\" is not a link");
        await Expect(preview.GetByRole(AriaRole.Link, new() { Name = "x", Exact = true })).ToHaveCountAsync(0);
        var ok = preview.GetByRole(AriaRole.Link, new() { Name = "ok", Exact = true });
        await Expect(ok).ToHaveAttributeAsync("href", "https://example.com");
        await Expect(ok).ToHaveAttributeAsync("target", "_blank");
        await Expect(ok).ToHaveAttributeAsync("rel", "noopener noreferrer");

        await Step(4, "Press Ctrl+S");
        await form.SaveAsync();
        await Expect(form.UnsavedChanges).ToBeHiddenAsync();
        await Expect(Page).Not.ToHaveTitleAsync(DiscardChangesDialog.DirtyTitle());

        await Step(5, "Reload the annotation's page");
        await detail.OpenFormAsync(key);
        await Expect(form.Title).ToHaveValueAsync(title);
        await Expect(form.Description).ToHaveValueAsync(model.Description);
        await Expect(detail.StampsLink).ToHaveTextAsync(new Regex($@"·\s*Updated .+ by {Regex.Escape(user)}$"));
    }

    // ANN-FRM-02: Field limits show their messages and block Save.
    // A title over 200 characters gets its message and Save sends nothing; a relative documentation link gets its own
    // until it is an absolute https URL, which offers "Open the link"; a description over 10,000 characters gets the
    // count hint and its message. Within the limits the form saves, and a fresh load shows the saved title and link. The
    // lengths and the links come from the JSON model (AnnotationFormTests.json).
    [Test]
    [MethodDataSource(nameof(FieldLimits))]
    [TestCase(198)]
    [UserRole(Role.Editor)]
    public async Task AnnotationForm_FieldLimits_BlockSave(AnnotationLimitsModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("s", PlatformData.AnnotationPart());
        var model = Fill(declared);
        var key = model.Key;
        var title = PlatformData.Text(model.TitleLength);
        var link = model.Link;
        await InstallRequestRecorderAsync();
        var annotations = new AnnotationsPage(App, Routes);
        var detail = new AnnotationDetail(App, Routes);
        var form = new AnnotationForm(App);
        await annotations.OpenAsync();
        await annotations.BulkCreateAsync(key);

        await Step(1, "Open the subject and fill \"Title\" with 201 characters");
        await detail.OpenFormAsync(key);

        await form.Title.FillAsync(PlatformData.Text(model.TooLongTitleLength));
        await Expect(form.FieldMessage("At most 200 characters.")).ToBeVisibleAsync();

        await Step(2, "Click \"Save\"");
        await ClearRecordedRequestsAsync();
        await form.SaveButton.ClickAsync();
        await Expect(form.FieldMessage("At most 200 characters.")).ToBeVisibleAsync();
        await Because("no \"Annotation saved\" toast is shown");
        await App.ExpectNoToastAsync();
        await ExpectNoRequestAsync(IsWriteOf(key), $"a write of {key}");

        await Step(3, "Shorten \"Title\" and fill a relative \"Documentation link\"");
        await form.Title.FillAsync(title);
        await form.DocumentationLink.FillAsync(model.RelativeLink);
        await Expect(form.FieldMessage("At most 200 characters.")).ToHaveCountAsync(0);
        await Expect(form.FieldMessage("Use an absolute http(s) URL.")).ToBeVisibleAsync();

        await Step(4, "Change \"Documentation link\" to an https URL");
        await form.DocumentationLink.FillAsync(link);
        await Expect(form.FieldMessage("Use an absolute http(s) URL.")).ToHaveCountAsync(0);
        await Expect(form.OpenTheLinkButton).ToBeVisibleAsync();

        await Step(5, "Fill \"Description\" with 10,001 characters");
        await form.Description.FillAsync(PlatformData.Text(model.TooLongDescriptionLength));
        await Expect(form.FieldMessage(string.Create(CultureInfo.InvariantCulture, $"{model.TooLongDescriptionLength:N0} / 10,000"))).ToBeVisibleAsync();
        await Expect(form.FieldMessage("At most 10,000 characters.")).ToBeVisibleAsync();

        await Step(6, "Shorten \"Description\" to 9,000 characters and save");
        await form.Description.FillAsync(PlatformData.Text(model.DescriptionLength));
        await form.ClickSaveAsync();
        await Because("the character count hint is gone");
        await Expect(form.Panel.Root.GetByText(DescriptionCount())).ToHaveCountAsync(0);
        await Expect(form.FieldMessage("At most 10,000 characters.")).ToHaveCountAsync(0);

        await Step(7, "Reload the annotation's page");
        await detail.OpenFormAsync(key);
        await Expect(form.Title).ToHaveValueAsync(title);
        await Expect(form.DocumentationLink).ToHaveValueAsync(link);
    }

    // ANN-FRM-03: Disabled switch and validity dates drive the status.
    // The status follows what is saved: Disabled from the switch, Scheduled from a ValidFrom in the future and Expired
    // from an ExpiresAt in the past (both set in the JSON mode). A ValidFrom after ExpiresAt is refused under the editor
    // and nothing is written; after Revert, clearing Expires in the form makes the subject active again, which the
    // status filters of the list confirm. The key, the dates and the filters come from the JSON model
    // (AnnotationFormTests.json).
    [Test]
    [MethodDataSource(nameof(Dates))]
    [TestCase(200)]
    [UserRole(Role.Editor)]
    public async Task AnnotationForm_DisabledAndDates_DriveStatus(AnnotationDatesModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("s", PlatformData.AnnotationPart());
        var model = Fill(declared);
        var key = model.Key;
        await InstallRequestRecorderAsync();
        var annotations = new AnnotationsPage(App, Routes);
        var detail = new AnnotationDetail(App, Routes);
        var form = new AnnotationForm(App);
        await annotations.OpenAsync();
        await annotations.BulkCreateAsync(key);

        await Step(1, "Open the subject, turn on \"Disabled\" and save");
        await detail.OpenFormAsync(key);

        await form.DisabledSwitch.ClickAsync();
        await Expect(form.DisabledSwitch).ToBeCheckedAsync();
        await form.ClickSaveAsync();
        await Expect(detail.StatusBadge).ToHaveTextAsync("Disabled");

        await Step(2, "In JSON, enable it, start it in 10 days and save");
        await form.SelectModeAsync("JSON");
        await form.EditDocumentAsync(document =>
        {
            document["IsDisabled"] = false;
            document["ValidFrom"] = PlatformData.AnnotationInstant(model.StartsInDays);
        });
        await form.SaveAsync();
        await Expect(detail.StatusBadge).ToHaveTextAsync("Scheduled");

        await Step(3, "In JSON, drop the start, expire it yesterday and save");
        await form.EditDocumentAsync(document =>
        {
            document["ValidFrom"] = null;
            document["ExpiresAt"] = PlatformData.AnnotationInstant(model.ExpiresInDays);
        });
        await form.SaveAsync();
        await Expect(detail.StatusBadge).ToHaveTextAsync("Expired");

        await Step(4, "In JSON, start it after it expires and click \"Save\"");
        await form.EditDocumentAsync(document => document["ValidFrom"] = PlatformData.AnnotationInstant(model.StartsAfterExpiryInDays));
        await Because("the toast of the save before is closed");
        await App.ExpectToastsGoneAsync();
        await ClearRecordedRequestsAsync();
        await form.SaveButton.ClickAsync();
        await Expect(form.DocumentAlerts.Filter(new() { HasText = "Expires must be after Valid from." })).ToHaveTextAsync("ExpiresAt Expires must be after Valid from.");
        await Because("no toast is shown");
        await App.ExpectNoToastAsync();
        await Expect(detail.StatusBadge).ToHaveTextAsync("Expired");
        await ExpectNoRequestAsync(IsWriteOf(key), $"a write of {key}");

        await Step(5, "Revert, switch to \"Form\", clear \"Expires\" and save");
        await form.RevertButton.ClickAsync();
        await form.SelectModeAsync("Form");
        await form.ExpiresClearButton.ClickAsync();
        await Expect(form.ExpiresClearButton).ToHaveCountAsync(0);
        await form.ClickSaveAsync();
        await Because("the \"Expires\" date is empty");
        await Expect(form.ExpiresDate.GetByRole(AriaRole.Spinbutton, new() { NameRegex = YearSegment() })).ToHaveTextAsync("yyyy");
        await Expect(detail.StatusBadge).ToHaveTextAsync("Active");

        await Step(6, "Close the detail and filter by active, then by expired");
        await detail.CloseAsync();
        await annotations.FilterAsync(model.ActiveFilter);
        await Expect(annotations.Item(key)).ToBeVisibleAsync();
        await annotations.FilterAsync(model.ExpiredFilter);
        await Expect(annotations.NoMatchingAnnotations).ToBeVisibleAsync();
    }

    // ANN-FRM-04: JSON and YAML modes edit the annotation and guard the key fields.
    // The JSON mode (?format=json) edits the whole annotation and saves a title. A changed AnnotationKey is refused
    // under the editor, disables Save and keeps the mode until it is fixed; after Revert the YAML mode (?format=yaml)
    // shows the saved title, and Ctrl+Shift+F cycles back to the form, which the URL no longer names. The keys and the
    // title come from the JSON model (AnnotationFormTests.json).
    [Test]
    [MethodDataSource(nameof(Documents))]
    [TestCase(202)]
    [UserRole(Role.Editor)]
    public async Task AnnotationForm_JsonAndYaml_EditAndGuardKeyFields(AnnotationDocumentModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("s", PlatformData.AnnotationPart());
        Placeholders.Set("t", PlatformData.Title());
        var model = Fill(declared);
        var key = model.Key;
        var title = model.Title;
        var annotations = new AnnotationsPage(App, Routes);
        var detail = new AnnotationDetail(App, Routes);
        var form = new AnnotationForm(App);
        await annotations.OpenAsync();
        await annotations.BulkCreateAsync(key);

        await Step(1, "Open the subject and switch to \"JSON\"");
        await detail.OpenFormAsync(key);

        await form.SelectModeAsync("JSON");
        await App.ExpectQueryAsync("format", "json");
        await Expect(form.Document.Content).ToContainTextAsync($"\"AnnotationKey\": \"{key}\"");

        await Step(2, "Set the title in the JSON text and click \"Save\"");
        await form.EditDocumentAsync(document => document["Title"] = title);
        await form.ClickSaveAsync();

        await Step(3, "Change \"AnnotationKey\" in the JSON text");
        await form.EditDocumentAsync(document => document["AnnotationKey"] = model.ChangedKey);
        await Expect(form.DocumentAlerts.Filter(new() { HasText = "is part of the key" })).ToHaveTextAsync("AnnotationKey is part of the key and cannot change.");
        await Expect(form.SaveButton).ToBeDisabledAsync();

        await Step(4, "Switch to \"Form\"");
        await form.Mode("Form").ClickAsync();
        await Expect(App.Toast("Fix the syntax error first")).ToBeVisibleAsync();
        await Because("the mode stays JSON");
        await Expect(form.Mode("JSON")).ToHaveAttributeAsync("aria-checked", "true");
        await App.ExpectQueryAsync("format", "json");

        await Step(5, "Click \"Revert\", then switch to \"YAML\"");
        await form.RevertButton.ClickAsync();
        await Because("the key's alert is gone");
        await Expect(form.DocumentAlerts.Filter(new() { HasText = "is part of the key" })).ToHaveCountAsync(0);
        await form.SelectModeAsync("YAML");
        await App.ExpectQueryAsync("format", "yaml");
        await Verify($"the YAML document holds \"Title: \" and the title \"{title}\"", async () =>
        {
            var yaml = await form.Document.TextAsync();
            if (!yaml.Contains("Title: ", StringComparison.Ordinal) || !yaml.Contains(title, StringComparison.Ordinal))
            {
                Assert.Fail($"The YAML document should hold 'Title: ' and the title '{title}'; it is:\n{yaml}");
            }
        });

        await Step(6, "Press Ctrl+Shift+F");
        await form.Document.Content.PressAsync("ControlOrMeta+Shift+F");
        await Expect(form.Mode("Form")).ToHaveAttributeAsync("aria-checked", "true");
        await App.ExpectQueryAsync("format", null);
        await Expect(form.Title).ToHaveValueAsync(title);
    }

    // ANN-FRM-05: Labels: create one, reuse it on a second annotation and filter by it.
    // A new label is created in the first subject's Labels and saved, so the label: filter lists it; in the second
    // subject the same label is a suggestion with its count of 1 and no Create option, and once it is saved there the
    // filter lists both. The subjects, the label and the filters come from the JSON model (AnnotationFormTests.json).
    [Test]
    [MethodDataSource(nameof(SharedLabels))]
    [TestCase(205)]
    [UserRole(Role.Editor)]
    public async Task AnnotationForm_Labels_CreateReuseAndFilter(AnnotationLabelModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("s1", PlatformData.AnnotationPart());
        Placeholders.Set("s2", PlatformData.AnnotationPart());
        Placeholders.Set("l", PlatformData.LabelName());
        var model = Fill(declared);
        var first = model.First.Key;
        var second = model.Second.Key;
        var label = model.Label;
        var annotations = new AnnotationsPage(App, Routes);
        var detail = new AnnotationDetail(App, Routes);
        var form = new AnnotationForm(App);
        await annotations.OpenAsync();
        await annotations.BulkCreateAsync(first, second);
        await annotations.WaitForCatalogAsync();

        await Step(1, "Open the first subject, create a label and save");
        await annotations.FilterAsync(model.First.Filter);
        await annotations.OpenAnnotationFromListAsync(first);
        await Expect(form.Panel.Root.GetByTestId("annotation-identity")).ToHaveTextAsync(first);
        await form.AddLabelAsync(label, existing: false);
        await form.ClickSaveAsync();
        await Expect(form.LabelTag(label)).ToBeVisibleAsync();

        await Step(2, "Close the detail and filter by the label");
        await detail.CloseAsync();
        await annotations.FilterAsync(model.LabelFilter);
        await Because("the filter finds 1 annotation");
        await Expect(annotations.FilterCount).ToHaveTextAsync(AnnotationsPage.FilterCountOf(1));
        await Expect(annotations.Item(first)).ToBeVisibleAsync();
        if (Page.ViewportSize is not { Width: < AnnotationsPage.GridWidth })
        {
            await Expect(await annotations.GridCellAsync(first, "Labels")).ToContainTextAsync(label);
        }

        await Step(3, "Open the second subject and type the label");
        await annotations.FilterAsync(model.Second.Filter);
        await annotations.OpenAnnotationFromListAsync(second);
        await Expect(form.Panel.Root.GetByTestId("annotation-identity")).ToHaveTextAsync(second);
        await form.Labels.FillAsync(label);
        await Expect(form.LabelOption(label, 1)).ToBeVisibleAsync();
        await Expect(form.CreateLabelOption(label)).ToHaveCountAsync(0);

        await Step(4, "Pick the label and click \"Save\"");
        await form.LabelOption(label, 1).ClickAsync();
        await Expect(form.LabelTag(label)).ToBeVisibleAsync();
        await form.Panel.Root.GetByTestId("annotation-identity").ClickAsync();
        await form.ClickSaveAsync();

        await Step(5, "Close the detail and filter by the label");
        await detail.CloseAsync();
        await annotations.FilterAsync(model.LabelFilter);
        await Because("the filter finds 2 annotations");
        await Expect(annotations.FilterCount).ToHaveTextAsync(AnnotationsPage.FilterCountOf(2));
    }

    // ANN-FRM-06: Values editor: typed rows, duplicate keys and Edit all as JSON.
    // Values starts empty. A string row and a number row are added with their keys, types and values; a third row with
    // a key that is taken is reported as a duplicate until it is removed, and the two rows save. "Edit all as JSON/YAML"
    // shows the saved map with its types, and has:values lists the subject. The key, the values and the filter come from
    // the JSON model (AnnotationFormTests.json).
    [Test]
    [MethodDataSource(nameof(ValueRows))]
    [TestCase(207)]
    [UserRole(Role.Editor)]
    public async Task AnnotationForm_Values_TypedRowsAndDuplicates(AnnotationValuesModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("s", PlatformData.AnnotationPart());
        var model = Fill(declared);
        var key = model.Key;

        // The two rows in the order of the model: a text, the type that a new row has, and a number.
        var (textKey, text) = (model.Values.GetAt(0).Key, model.Values.GetAt(0).Value!.GetValue<string>());
        var (numberKey, number) = (model.Values.GetAt(1).Key, model.Values.GetAt(1).Value!.ToJsonString());

        var annotations = new AnnotationsPage(App, Routes);
        var detail = new AnnotationDetail(App, Routes);
        var form = new AnnotationForm(App);
        await annotations.OpenAsync();
        await annotations.BulkCreateAsync(key);

        await Step(1, "Open the subject");
        await detail.OpenFormAsync(key);
        await Expect(form.NoValues).ToBeVisibleAsync();

        await Step(2, "Add the value \"region\" with \"eu\"");
        await form.AddValueButton.ClickAsync();
        await form.ValueKey(0).FillAsync(textKey);
        await form.Value(0).FillAsync(text);
        await Because("the value is the only row");
        await Expect(form.ValueKeys).ToHaveCountAsync(1);
        await Expect(form.ValueKey(0)).ToHaveValueAsync(textKey);
        await Expect(form.ValueType(0)).ToHaveTextAsync("string");
        await Expect(form.Value(0)).ToHaveValueAsync(text);

        await Step(3, "Add the number value \"retries\" with 3");
        await form.AddValueButton.ClickAsync();
        await form.ValueKey(1).FillAsync(numberKey);
        await form.SetValueTypeAsync(1, "number");
        await form.Value(1).FillAsync(number);
        await form.Value(1).BlurAsync();
        await Expect(form.ValueKeys).ToHaveCountAsync(2);
        await Expect(form.ValueKey(1)).ToHaveValueAsync(numberKey);
        await Expect(form.ValueType(1)).ToHaveTextAsync("number");
        await Expect(form.Value(1)).ToHaveValueAsync(number);

        await Step(4, "Add another value with the key \"retries\"");
        await form.AddValueButton.ClickAsync();
        await form.ValueKey(2).FillAsync(numberKey);
        await Expect(form.DuplicateKeys).ToHaveTextAsync($"Duplicate keys: {numberKey}");

        await Step(5, "Remove the last \"retries\" and click \"Save\"");
        await form.RemoveValueButton(numberKey).Last.ClickAsync();
        await Because("the duplicate message is gone");
        await Expect(form.DuplicateKeys).ToHaveCountAsync(0);
        await form.ClickSaveAsync();

        await Step(6, "Reload and turn on \"Edit all as JSON/YAML\"");
        await detail.OpenFormAsync(key);
        await Expect(form.ValuesEditAllLabel).ToBeVisibleAsync();
        await form.ValuesEditAllLabel.ClickAsync();
        await Expect(form.ValuesEditAllSwitch).ToBeCheckedAsync();
        var values = JsonNode.Parse(await TextOfAsync(form.ValuesDocument));
        if (!JsonNode.DeepEquals(values, model.Values))
        {
            Assert.Fail($"The editor Values should hold {model.Values.ToJsonString()}; it holds {values?.ToJsonString()}.");
        }

        await Expect(form.ValuesDocument.Content).ToContainTextAsync($"\"{textKey}\": \"{text}\"");
        await Expect(form.ValuesDocument.Content).ToContainTextAsync($"\"{numberKey}\": {number}");

        await Step(7, "Close the detail and filter the subjects with values");
        await detail.CloseAsync();
        await annotations.FilterAsync(model.Filter);
        await Expect(annotations.Item(key)).ToBeVisibleAsync();
    }

    // ANN-FRM-07: Unit fields: unit type, definition and the Cron hint.
    // A bulk-created unit starts as UnitType event with the definition unknown. Time explains itself and its Cron
    // definition, a definition without 5 or 6 fields gets the hint (which never blocks), an empty one its message, and
    // a Cron definition saves, which the JSON mode shows. A responsibility has no Unit fields. The unit, its type and the
    // definitions come from the JSON model (AnnotationFormTests.json).
    [Test]
    [MethodDataSource(nameof(UnitDefinitions))]
    [TestCase(218)]
    [UserRole(Role.Editor)]
    public async Task AnnotationForm_UnitFields_TypeDefinitionAndCronHint(UnitDefinitionModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("r", PlatformData.AnnotationPart());
        Placeholders.Set("u", PlatformData.AnnotationPart());
        var model = Fill(declared);
        var unit = model.Unit;
        var responsibility = PlatformData.AncestorKey(unit, PlatformData.Responsibility);
        var annotations = new AnnotationsPage(App, Routes);
        var detail = new AnnotationDetail(App, Routes);
        var form = new AnnotationForm(App);
        await annotations.OpenAsync();
        await annotations.BulkCreateAsync(unit);

        await Step(1, "Open the unit");
        await detail.OpenFormAsync(unit);

        await Expect(form.UnitFields).ToBeVisibleAsync();
        await Expect(form.UnitType).ToHaveValueAsync("event");
        await Expect(form.UnitDefinition).ToHaveValueAsync("unknown");

        await Step(2, "Pick \"Time\" in \"Unit type\"");
        await form.UnitType.FillAsync(model.UnitType);

        // The option's name goes on with its description.
        await Page.GetByRole(AriaRole.Option, new() { NameRegex = new Regex($"^{Regex.Escape(model.UnitType)}") }).ClickAsync();
        await Expect(form.UnitType).ToHaveValueAsync(model.UnitType);
        await Expect(form.UnitFields.GetByText("A job that runs on a schedule.", new() { Exact = true })).ToBeVisibleAsync();
        await Expect(form.UnitFields.GetByText("A Cron expression. The annotation time zone controls when it runs.", new() { Exact = true })).ToBeVisibleAsync();

        await Step(3, "Set \"Unit definition\" to \"*/15 * *\"");
        await form.UnitDefinition.FillAsync(model.ShortDefinition);
        await Expect(form.UnitCronHint).ToHaveTextAsync("A Cron expression usually has 5 or 6 fields, for example */15 * * * *.");

        await Step(4, "Clear \"Unit definition\"");
        await form.UnitDefinition.FillAsync(string.Empty);
        await Expect(form.FieldMessage("Enter a unit definition.")).ToBeVisibleAsync();

        await Step(5, "Set \"Unit definition\" to \"0 2 * * *\" and save");
        await form.UnitDefinition.FillAsync(model.Definition);
        await Expect(form.FieldMessage("Enter a unit definition.")).ToHaveCountAsync(0);
        await form.ClickSaveAsync();
        await Because("no Cron hint is shown");
        await Expect(form.UnitCronHint).ToHaveCountAsync(0);

        await Step(6, "Switch to \"JSON\"");
        await form.SelectModeAsync("JSON");
        var document = await form.ReadDocumentAsync();

        // The document has the type in lower case.
        var unitType = model.UnitType.ToLowerInvariant();
        if (document["UnitType"]?.GetValue<string>() != unitType || document["UnitDefinition"]?.GetValue<string>() != model.Definition)
        {
            Assert.Fail($"The annotation document should hold \"UnitType\": \"{unitType}\" and \"UnitDefinition\": \"{model.Definition}\"; it is {document.ToJsonString()}.");
        }

        await Expect(form.Document.Content).ToContainTextAsync($"\"UnitType\": \"{unitType}\"");
        await Expect(form.Document.Content).ToContainTextAsync($"\"UnitDefinition\": \"{model.Definition}\"");

        await Step(7, "Open the unit's responsibility");
        await detail.OpenFormAsync(responsibility);
        await Expect(form.Title).ToBeVisibleAsync();
        await Because("a responsibility has no \"Unit\" fields");
        await Expect(form.UnitFields).ToHaveCountAsync(0);
    }

    // ANN-FRM-08: Unsaved changes: Revert, Keep editing and Discard.
    // An edited title marks the form as unsaved, and Revert drops it. Edited again, leaving the detail asks "Discard
    // changes?": Keep editing stays with the draft, and Discard on the next guarded navigation (another row on a wide
    // screen, Back to the list on a phone) goes on without saving. The subjects, their filter and the title come from the
    // JSON model (AnnotationFormTests.json).
    [Test]
    [MethodDataSource(nameof(Drafts))]
    [TestCase(219)]
    [UserRole(Role.Editor)]
    public async Task AnnotationForm_UnsavedChanges_RevertKeepOrDiscard(AnnotationDraftModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("p", PlatformData.AnnotationKeySetPrefix(PlatformData.Subject).Split('.')[1]);
        Placeholders.Set("t", PlatformData.Title());
        var model = Fill(declared);
        var keys = model.Keys;
        var title = model.Title;
        var wide = Page.ViewportSize is not { Width: < DetailPanel.OverlayWidth };
        var annotations = new AnnotationsPage(App, Routes);
        var detail = new AnnotationDetail(App, Routes);
        var form = new AnnotationForm(App);
        var discard = new DiscardChangesDialog(App);
        await annotations.OpenAsync();
        await annotations.BulkCreateAsync(keys);
        await annotations.WaitForCatalogAsync();
        await annotations.FilterAsync(model.Filter);

        await Step(1, "Open the first subject and fill \"Title\"");
        await annotations.OpenAnnotationFromListAsync(keys[0]);
        await Expect(detail.Identity).ToHaveTextAsync(keys[0]);
        await form.Title.FillAsync(title);
        await Expect(form.UnsavedChanges).ToBeVisibleAsync();
        await Expect(form.RevertButton).ToBeEnabledAsync();

        await Step(2, "Click \"Revert\"");
        await form.RevertButton.ClickAsync();
        await Expect(form.Title).ToHaveValueAsync(string.Empty);
        await Because("\"Unsaved changes\" is gone");
        await Expect(form.UnsavedChanges).ToHaveCountAsync(0);

        await Step(3, "Fill \"Title\" again and close the detail");
        await form.Title.FillAsync(title);
        await detail.Panel.LeaveButton.ClickAsync();
        await discard.ExpectOpenAsync();
        await Expect(discard.Root).ToHaveAccessibleDescriptionAsync(DiscardChangesDialog.DescriptionText);

        await Step(4, "Click \"Keep editing\"");
        await discard.KeepEditingAsync();
        await App.ExpectAtAsync(Routes.Annotation(keys[0]));
        await Expect(form.Title).ToHaveValueAsync(title);

        await Step(5, "Click the second subject (phone: \"Back to the list\")");
        if (wide)
        {
            await annotations.AnnotationOpener(keys[1]).ClickAsync();
        }
        else
        {
            await detail.Panel.LeaveButton.ClickAsync();
        }

        await discard.ExpectOpenAsync();

        await Step(6, "Click \"Discard\"");
        await discard.DiscardAsync();
        if (wide)
        {
            await App.ExpectAtAsync(Routes.Annotation(keys[1]));
            await Expect(detail.Identity).ToHaveTextAsync(keys[1]);
        }
        else
        {
            await App.ExpectAtAsync(Routes.Annotations);
            await Expect(detail.Panel.Root).ToHaveCountAsync(0);
        }

        await Step(7, "Open the first subject again");
        await annotations.OpenAnnotationFromListAsync(keys[0]);
        await Expect(detail.Identity).ToHaveTextAsync(keys[0]);
        await Because("nothing was saved, so \"Title\" is empty");
        await Expect(form.Title).ToHaveValueAsync(string.Empty);
    }

    // The whole text of an editor once it shows.
    private static async Task<string> TextOfAsync(CodeEditor editor)
    {
        await Expect(editor.Content).ToBeVisibleAsync();
        return await editor.TextAsync();
    }

    // The description's count hint, "<n> / 10,000", shown above 9,000 characters.
    [GeneratedRegex(@"^[\d,]+ / 10,000$")]
    private static partial Regex DescriptionCount();

    // The segment "year," of a date field.
    [GeneratedRegex("^year")]
    private static partial Regex YearSegment();
}
