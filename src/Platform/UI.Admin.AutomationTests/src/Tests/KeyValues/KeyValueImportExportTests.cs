using System.Text;
using System.Text.Json.Nodes;
using _42.Platform.UI.Admin.Automation.Data;
using _42.Platform.UI.Admin.Automation.Pages;
using _42.Platform.UI.Admin.Automation.Support;
using _42.Testing.UI.Automation;
using _42.Testing.UI.Automation.Runtime.TUnit;
using Microsoft.Playwright;
using static _42.Platform.UI.Admin.Automation.Support.KeyValueExportFiles;
using static Microsoft.Playwright.Assertions;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.KeyValues;

// Import and Export: Import in three steps (source, review, result) with .env lines and Mark keys matching, a key/value
// document from a file followed by a flat JSON plan of create, update and unchanged, refused text and invalid keys, and
// Replace under a prefix with Undo deletes; Export as .env, flat JSON and the key/value document, without and with the
// secret values. Imported keys are "<prefix>.<name>" under a generated prefix; a Replace and the exports run in a
// disposable project, so they never touch or carry other keys.
[Area(Area.KeyValues)]
public sealed class KeyValueImportExportTests : PlatformTest
{
    private const string LeftOutTitle = "1 secret(s) left out";
    private const string LeftOutDescription = "The .env and flat formats carry values only; export the key/value document, or include the secret values.";
    private const string WithSecretsTitle = "The file contains secret values";
    private const string WithSecretsDescription = "Store it where it belongs, then delete it.";

    // A download of a whole format can take a while on a live view with many keys.
    private const int DownloadTimeoutMs = 30_000;

    // The model of KeyValues_ImportDotEnv_MarksPasswordAsSecret (JsonModels).
    public static IEnumerable<TestDataRow<KeyValueDotEnvModel>> DotEnvImports()
        => JsonModels.Read<KeyValueDotEnvModel>(typeof(KeyValueImportExportTests), nameof(KeyValues_ImportDotEnv_MarksPasswordAsSecret));

    // The model of KeyValues_ImportDocumentThenFlat_PlansEachAction (JsonModels).
    public static IEnumerable<TestDataRow<KeyValueDocumentModel>> DocumentImports()
        => JsonModels.Read<KeyValueDocumentModel>(typeof(KeyValueImportExportTests), nameof(KeyValues_ImportDocumentThenFlat_PlansEachAction));

    // The model of KeyValues_ImportUnreadableText_StaysOnSource (JsonModels).
    public static IEnumerable<TestDataRow<KeyValueUnreadableImportModel>> UnreadableImports()
        => JsonModels.Read<KeyValueUnreadableImportModel>(typeof(KeyValueImportExportTests), nameof(KeyValues_ImportUnreadableText_StaysOnSource));

    // The model of KeyValues_ImportReplaceUnderPrefix_UndoRestores (JsonModels).
    public static IEnumerable<TestDataRow<KeyValueReplaceModel>> Replaces()
        => JsonModels.Read<KeyValueReplaceModel>(typeof(KeyValueImportExportTests), nameof(KeyValues_ImportReplaceUnderPrefix_UndoRestores));

    // The model of KeyValues_ExportWithoutSecrets_LeavesSecretsOut (JsonModels).
    public static IEnumerable<TestDataRow<KeyValuePublicAndSecretModel>> ExportsWithoutSecrets()
        => JsonModels.Read<KeyValuePublicAndSecretModel>(typeof(KeyValueImportExportTests), nameof(KeyValues_ExportWithoutSecrets_LeavesSecretsOut));

    // The model of KeyValues_ExportWithSecrets_IncludesValues (JsonModels).
    public static IEnumerable<TestDataRow<KeyValuePublicAndSecretModel>> ExportsWithSecrets()
        => JsonModels.Read<KeyValuePublicAndSecretModel>(typeof(KeyValueImportExportTests), nameof(KeyValues_ExportWithSecrets_IncludesValues));

    // KV-IEX-01: Import .env lines and mark the password key as a secret.
    // .env lines become keys ('__' is '.', lower case) that all start Public; Mark keys matching "*password*" gives the
    // password the Standard level and masks its value. The dry run plans two creates, Import writes version 1 of each,
    // and the password is a Standard secret with the imported value, the host a public value. The two lines and the
    // password's level come from the JSON model (KeyValueImportExportTests.json).
    [Test]
    [MethodDataSource(nameof(DotEnvImports))]
    [TestCase(189)]
    [UserRole(Role.Secrets)]
    public async Task KeyValues_ImportDotEnv_MarksPasswordAsSecret(KeyValueDotEnvModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        var prefix = Placeholders.Set("prefix", PlatformData.KeyValuePrefix());
        Placeholders.Set("env", PlatformData.ToEnvKey(prefix));
        Placeholders.Set("w", PlatformData.Slug("secret"));
        var model = Fill(declared);

        // The pairs that the import makes of the two lines.
        var host = KeyValueEntry.FromEnvLine(model.HostLine);
        var password = KeyValueEntry.FromEnvLine(model.PasswordLine);

        var keyValues = new KeyValuesPage(App, Routes);
        await keyValues.OpenAsync();

        await Step(1, "Click \"Import\"");
        var import = new KeyValueImportDialog(App);
        await import.OpenAsync();
        await Expect(import.Root).ToHaveAccessibleDescriptionAsync($"Into {Routes.Organization}/{Routes.Project}, view {Routes.View}.");
        await Expect(import.CurrentStep).ToHaveTextAsync("1. Source");
        await Expect(import.NextButton).ToBeDisabledAsync();

        await Step(2, "Paste the .env lines into \"Or paste the text\", click \"Next\"");
        await import.PasteAndReviewAsync($"{model.HostLine}\n{model.PasswordLine}");
        await Expect(import.CurrentStep).ToHaveTextAsync("2. Review");
        await Expect(import.Label(".env")).ToBeVisibleAsync();
        await Expect(import.Label("2 row(s)")).ToBeVisibleAsync();
        await Expect(import.Level(host.Key)).ToHaveTextAsync("Public");
        await Expect(import.RowValue(host.Key)).ToHaveTextAsync(host.Value);
        await Expect(import.Level(password.Key)).ToHaveTextAsync("Public");
        await Expect(import.RowValue(password.Key)).ToHaveTextAsync(password.Value);

        await Step(3, "Pick \"Standard\" in \"as\" for the keys matching \"password\", click \"Mark\"");
        await Expect(import.MarkPattern).ToHaveValueAsync("*password*");
        await import.MarkAsync(model.Level);
        await Expect(import.Level(password.Key)).ToHaveTextAsync(model.Level);
        await Expect(import.RowValue(password.Key)).ToHaveTextAsync(KeyValuesPage.MaskedValue);
        await Expect(import.Level(host.Key)).ToHaveTextAsync("Public");

        await Step(4, "Click \"Check\"");
        await Expect(import.ImportButton).ToBeDisabledAsync();
        await import.CheckAsync();
        await Expect(import.Plan).ToHaveTextAsync("Plan: 2 create");
        await Expect(import.Line("Create", host.Key)).ToBeVisibleAsync();
        await Expect(import.Line("Create", password.Key)).ToBeVisibleAsync();
        await Expect(import.ImportButton).ToBeEnabledAsync();

        await Step(5, "Click \"Import\" in the dialog");
        await import.ImportAsync();
        await Expect(import.CurrentStep).ToHaveTextAsync("3. Result");
        await Expect(import.ResultCounts).ToHaveTextAsync("2 create");
        await ExpectVersionAsync(import.Line("Create", host.Key), 1);
        await ExpectVersionAsync(import.Line("Create", password.Key), 1);

        await Step(6, "Click \"Done\", open the password's key by URL");
        await import.DoneAsync();
        var passwordDetail = new KeyValueDetail(App, Routes, password.Key);
        await passwordDetail.OpenAsync();
        await Expect(passwordDetail.LevelBadge).ToHaveTextAsync(model.Level);
        await Expect(passwordDetail.SecretValue).ToHaveTextAsync(KeyValuesPage.MaskedValue);
        var revealed = await passwordDetail.RevealAsync();
        await Expect(revealed).ToHaveTextAsync(password.Value);

        await Step(7, "Open the host's key by URL");
        var hostDetail = new KeyValueDetail(App, Routes, host.Key);
        await hostDetail.OpenAsync();
        await Expect(hostDetail.Value).ToHaveValueAsync(host.Value);
        await Expect(hostDetail.LevelBadge).ToHaveTextAsync("Public");
    }

    // KV-IEX-02: Import a key/value document from a file, then a flat JSON plan of create, update and unchanged.
    // A key/value document chosen as a file fills the text and keeps its levels (no Mark for a document), and its import
    // creates three keys. A flat JSON over them then plans the same value as unchanged, a new value as an update and a
    // new key as a create, and leaves the unlisted secret alone; the update makes version 2. The file's name, its
    // document and the flat JSON come from the JSON model (KeyValueImportExportTests.json).
    [Test]
    [MethodDataSource(nameof(DocumentImports))]
    [TestCase(190)]
    [UserRole(Role.Secrets)]
    public async Task KeyValues_ImportDocumentThenFlat_PlansEachAction(KeyValueDocumentModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("prefix", PlatformData.KeyValuePrefix());
        Placeholders.Set("w", PlatformData.Slug("secret"));
        var model = Fill(declared);
        var document = model.Document.ToJsonString();

        // What the flat object does to the pairs of the document: one keeps its value, one gets another, one is new, and
        // the secret is not listed.
        var items = model.Document["Items"]!.AsArray()
            .Select(item => (
                Pair: new KeyValueEntry(item!["Key"]!.GetValue<string>(), item["Value"]!.GetValue<string>()),
                Level: ProtectionLevels.Label(item["Protection"]!.GetValue<string>())))
            .ToList();
        var flat = model.Flat.Select(pair => new KeyValueEntry(pair.Key, pair.Value!.GetValue<string>())).ToList();
        var unchanged = flat.Single(pair => items.Any(item => item.Pair == pair));
        var updated = flat.Single(pair => items.Any(item => item.Pair.Key == pair.Key && item.Pair.Value != pair.Value));
        var created = flat.Single(pair => items.All(item => item.Pair.Key != pair.Key));
        var secret = items.Single(item => !model.Flat.ContainsKey(item.Pair.Key));

        var keyValues = new KeyValuesPage(App, Routes);
        await keyValues.OpenAsync();

        await Step(1, "Click \"Import\", choose the file kv.json in \"File\"");
        var import = new KeyValueImportDialog(App);
        await import.OpenAsync();
        await import.FileInput.SetInputFilesAsync(new FilePayload { Name = model.FileName, MimeType = "application/json", Buffer = Encoding.UTF8.GetBytes(document) });
        await Expect(import.Text).ToHaveValueAsync(document);

        await Step(2, "Click \"Next\"");
        await import.NextAsync();
        await Expect(import.Label("Key/value document")).ToBeVisibleAsync();
        await Expect(import.Label("3 row(s)")).ToBeVisibleAsync();
        await Expect(import.Level(secret.Pair.Key)).ToHaveTextAsync(secret.Level);
        await Expect(import.RowValue(secret.Pair.Key)).ToHaveTextAsync(KeyValuesPage.MaskedValue);
        await Expect(import.MarkPattern).ToHaveCountAsync(0);

        await Step(3, "Click \"Check\", \"Import\" and \"Done\"");
        await import.CheckAsync();
        await Expect(import.Plan).ToHaveTextAsync("Plan: 3 create");
        await import.ImportAsync();
        await import.DoneAsync();

        await Step(4, "Click \"Import\", paste a flat JSON object, click \"Next\"");
        await import.OpenAsync();
        await import.PasteAndReviewAsync(model.Flat.ToJsonString());
        await Expect(import.Label("Flat JSON")).ToBeVisibleAsync();
        await Expect(import.Label("3 row(s)")).ToBeVisibleAsync();

        await Step(5, "Click \"Check\"");

        // The counts follow the order of the response, so each part is asserted on its own.
        await import.CheckAsync();
        foreach (var count in new[] { "1 unchanged", "1 update", "1 create" })
        {
            await Expect(import.Plan).ToContainTextAsync(count);
        }

        await Expect(import.Line("Unchanged", unchanged.Key)).ToBeVisibleAsync();
        await Expect(import.Line("Update", updated.Key)).ToBeVisibleAsync();
        await Expect(import.Line("Create", created.Key)).ToBeVisibleAsync();
        await Expect(import.LinesOf(secret.Pair.Key)).ToHaveCountAsync(0);

        await Step(6, "Click \"Import\" in the dialog");
        await import.ImportAsync();
        foreach (var count in new[] { "1 unchanged", "1 update", "1 create" })
        {
            await Expect(import.ResultCounts).ToContainTextAsync(count);
        }

        await ExpectVersionAsync(import.Line("Update", updated.Key), 2);
        await ExpectVersionAsync(import.Line("Create", created.Key), 1);

        await Step(7, "Click \"Done\", open the updated key and the secret by URL");
        await import.DoneAsync();
        var updatedDetail = new KeyValueDetail(App, Routes, updated.Key);
        await updatedDetail.OpenAsync();
        await Expect(updatedDetail.Value).ToHaveValueAsync(updated.Value);
        await Expect(updatedDetail.Version).ToHaveTextAsync("v2");

        var untouched = new KeyValueDetail(App, Routes, secret.Pair.Key);
        await untouched.OpenAsync();
        await Expect(untouched.LevelBadge).ToHaveTextAsync(secret.Level);
        await Expect(untouched.Version).ToHaveTextAsync("v1");
    }

    // KV-IEX-03: Import refuses unreadable text and invalid keys.
    // Next needs a text, and text of no known format stays on the source with an error; an invalid .env key is counted
    // and blocks Check and Import, Back keeps the text, and without the invalid line Check is enabled. Cancel imports
    // nothing. The text and the two lines come from the JSON model (KeyValueImportExportTests.json).
    [Test]
    [MethodDataSource(nameof(UnreadableImports))]
    [TestCase(191)]
    [UserRole(Role.Editor)]
    public async Task KeyValues_ImportUnreadableText_StaysOnSource(KeyValueUnreadableImportModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        var prefix = Placeholders.Set("prefix", PlatformData.KeyValuePrefix());
        Placeholders.Set("env", PlatformData.ToEnvKey(prefix));
        var model = Fill(declared);
        var withInvalid = $"{model.ValidLine}\n{model.InvalidLine}";

        var keyValues = new KeyValuesPage(App, Routes);
        await keyValues.OpenAsync();

        await Step(1, "Click \"Import\"");
        var import = new KeyValueImportDialog(App);
        await import.OpenAsync();
        await Expect(import.NextButton).ToBeDisabledAsync();

        await Step(2, "Paste \"hello world\", click \"Next\"");
        await import.Text.FillAsync(model.Unreadable);
        await import.NextButton.ClickAsync();
        await Expect(import.Label(KeyValueImportDialog.UnreadableText)).ToBeVisibleAsync();
        await Expect(import.CurrentStep).ToHaveTextAsync("1. Source");
        await Expect(import.Text).ToBeVisibleAsync();
        await Expect(import.CheckButton).ToHaveCountAsync(0);

        await Step(3, "Replace the text with a valid and an invalid .env line, click \"Next\"");
        await import.Text.FillAsync(withInvalid);
        await import.NextAsync();
        await Expect(import.Label(".env")).ToBeVisibleAsync();
        await Expect(import.Label("2 row(s)")).ToBeVisibleAsync();
        await Expect(import.Label("1 invalid key(s)")).ToBeVisibleAsync();
        await Expect(import.CheckButton).ToBeDisabledAsync();
        await Expect(import.ImportButton).ToBeDisabledAsync();

        await Step(4, "Click \"Back\"");
        await import.BackAsync();
        await Expect(import.CurrentStep).ToHaveTextAsync("1. Source");
        await Expect(import.Text).ToHaveValueAsync(withInvalid);

        await Step(5, "Remove the invalid line, click \"Next\"");
        await import.Text.FillAsync(model.ValidLine);
        await import.NextAsync();
        await Expect(import.Label("1 row(s)")).ToBeVisibleAsync();
        await Expect(import.InvalidCount).ToHaveCountAsync(0);
        await Expect(import.CheckButton).ToBeEnabledAsync();

        await Step(6, "Click \"Back\", then \"Cancel\", open the imported key by URL");
        await import.BackAsync();
        await import.CancelAsync();
        var detail = new KeyValueDetail(App, Routes, KeyValueEntry.FromEnvLine(model.ValidLine).Key);
        await detail.OpenAsync();
        await Expect(detail.NotFoundAlert).ToBeVisibleAsync();
    }

    // KV-IEX-04: Replace under a prefix deletes the unlisted keys; Undo deletes restores them.
    // In a disposable project, a nested JSON creates two keys under a prefix; a Replace "Only under prefix" with one of
    // them plans that one as unchanged and deletes only the other (never the key outside the prefix), after the typed
    // confirmation; Undo deletes restores it with its value. The pair outside the prefix, the two documents and the prefix
    // come from the JSON model (KeyValueImportExportTests.json).
    [Test]
    [MethodDataSource(nameof(Replaces))]
    [TestCase(193)]
    [UserRole(Role.Owner)]
    [DisposableProject]
    public async Task KeyValues_ImportReplaceUnderPrefix_UndoRestores(KeyValueReplaceModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        var prefix = Placeholders.Set("prefix", PlatformData.KeyValuePrefix());
        var dot = prefix.IndexOf('.', StringComparison.Ordinal);
        var root = Placeholders.Set("root", prefix[..dot]);
        var name = Placeholders.Set("name", prefix[(dot + 1)..]);
        Placeholders.Set("outside", PlatformData.KeyValueKey());
        Placeholders.Set("outside-value", PlatformData.Slug("value"));
        var model = Fill(declared);
        var outside = model.Outside;

        // The two pairs of the nested document with their whole keys: the flat document keeps one and drops the other.
        var pairs = model.Nested[root]![name]!.AsObject().Select(pair => new KeyValueEntry($"{prefix}.{pair.Key}", pair.Value!.GetValue<string>())).ToList();
        var kept = pairs.Single(pair => model.Flat.ContainsKey(pair.Key));
        var dropped = pairs.Single(pair => !model.Flat.ContainsKey(pair.Key));
        var project = await CreateDisposableProjectAsync();

        var keyValues = new KeyValuesPage(App, project);
        await keyValues.OpenAsync();
        await keyValues.CreateAsync(outside.Key, outside.Value);
        await new KeyValueDetail(App, project, outside.Key).CloseAsync();

        await Step(1, "Click \"Import\", paste a nested JSON object, click \"Next\"");
        var import = new KeyValueImportDialog(App);
        await import.OpenAsync();
        await import.PasteAndReviewAsync(model.Nested.ToJsonString());
        await Expect(import.Label("Nested JSON")).ToBeVisibleAsync();
        await Expect(import.Label("2 row(s)")).ToBeVisibleAsync();
        await Expect(import.RowValue(kept.Key)).ToHaveTextAsync(kept.Value);
        await Expect(import.RowValue(dropped.Key)).ToHaveTextAsync(dropped.Value);

        await Step(2, "Click \"Check\", \"Import\" and \"Done\"");
        await import.CheckAsync();
        await Expect(import.Plan).ToHaveTextAsync("Plan: 2 create");
        await import.ImportAsync();
        await import.DoneAsync();

        await Step(3, "Click \"Import\", paste a flat JSON object, click \"Next\", pick the Replace mode and fill \"Only under prefix\"");
        await import.OpenAsync();
        await import.PasteAndReviewAsync(model.Flat.ToJsonString());
        await Expect(import.Label("Flat JSON")).ToBeVisibleAsync();
        await App.PickOptionAsync(import.Mode, KeyValueImportDialog.ReplaceMode);
        await import.Prefix.FillAsync(model.OnlyUnderPrefix);
        await Expect(import.Prefix).ToHaveValueAsync(model.OnlyUnderPrefix);

        await Step(4, "Click \"Check\"");

        // A Delete outside the prefix would delete keys the test did not create: only the dropped key may be planned.
        await import.CheckAsync();
        await Expect(import.Plan).ToContainTextAsync("1 unchanged");
        await Expect(import.Plan).ToContainTextAsync("1 delete");
        await Expect(import.Lines("Delete")).ToHaveCountAsync(1);
        await Expect(import.Line("Delete", dropped.Key)).ToBeVisibleAsync();
        await Expect(import.Line("Unchanged", kept.Key)).ToBeVisibleAsync();
        await Expect(import.LinesOf(outside.Key)).ToHaveCountAsync(0);

        await Step(5, "Click \"Import\" in the dialog");
        await import.ImportButton.ClickAsync();
        var replace = import.ReplaceDialog;
        await replace.ExpectOpenAsync();
        await Expect(replace.Description).ToHaveTextAsync("1 key(s) of the view that the document does not list will be deleted (restorable for the retention period).");
        await Expect(replace.ConfirmationInput).ToHaveAccessibleNameAsync($"Type {project.View} to confirm");
        await Expect(replace.Button("Replace")).ToBeDisabledAsync();

        await Step(6, "Type the view's name to confirm, click \"Replace\"");
        await replace.TypeConfirmationAsync(project.View);
        await replace.ConfirmAsync("Replace");

        await Expect(import.ResultAlert).ToBeVisibleAsync();
        await Expect(import.ResultCounts).ToContainTextAsync("1 unchanged");
        await Expect(import.ResultCounts).ToContainTextAsync("1 delete");
        await Expect(import.UndoDeletesButton).ToBeVisibleAsync();

        await Step(7, "Click \"Undo deletes\"");
        await import.UndoDeletesButton.ClickAsync();
        await Expect(App.Toast("1 key(s) restored")).ToBeVisibleAsync();
        await Expect(import.UndoDeletesButton).ToHaveCountAsync(0);

        await Step(8, "Click \"Done\", open the dropped key and the key outside the prefix by URL");
        await import.DoneAsync();
        var restored = new KeyValueDetail(App, project, dropped.Key);
        await restored.OpenAsync();
        await Expect(restored.Value).ToHaveValueAsync(dropped.Value);
        await Expect(restored.DeletedBadge).ToHaveCountAsync(0);

        var other = new KeyValueDetail(App, project, outside.Key);
        await other.OpenAsync();
        await Expect(other.Version).ToHaveTextAsync("v1");
    }

    // KV-IEX-05: Export .env, flat JSON and the key/value document without secret values.
    // Without "Include secret values" the .env and flat formats carry the public value and leave the secret out with a
    // warning, and the key/value document lists the secret with its level but no value; the secret's value is in no
    // file. In a disposable project, whose only secret is the test's: the warning counts every secret of the view. The
    // two pairs and the secret's level come from the JSON model (KeyValueImportExportTests.json).
    [Test]
    [MethodDataSource(nameof(ExportsWithoutSecrets))]
    [TestCase(194)]
    [UserRole(Role.Owner)]
    [DisposableProject]
    public async Task KeyValues_ExportWithoutSecrets_LeavesSecretsOut(KeyValuePublicAndSecretModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("k", PlatformData.KeyValueKey());
        Placeholders.Set("v", PlatformData.Slug("value"));
        Placeholders.Set("s", PlatformData.KeyValueKey());
        Placeholders.Set("w", PlatformData.Slug("secret"));
        var model = Fill(declared);
        var (publicEnvKey, secretEnvKey) = (PlatformData.ToEnvKey(model.Public.Key), PlatformData.ToEnvKey(model.Secret.Key));
        var project = await CreateDisposableProjectAsync();
        var fileName = $"{project.Organization}-{project.Project}-{project.View}";

        var keyValues = new KeyValuesPage(App, project);
        await keyValues.OpenAsync();
        await keyValues.CreateAsync(model.Public.Key, model.Public.Value);
        await new KeyValueDetail(App, project, model.Public.Key).CloseAsync();
        await keyValues.CreateSecretAsync(model.Secret.Key, model.Secret.Value, model.Level);
        await new KeyValueDetail(App, project, model.Secret.Key).CloseAsync();

        await Step(1, "Click \"Export\"");
        var export = new KeyValueExportMenu(App);
        await export.OpenAsync();
        await Expect(export.FormatItems).ToHaveTextAsync(KeyValueExportMenu.Formats);
        await Expect(export.IncludeSecretValues).ToHaveAttributeAsync("aria-checked", "false");

        await Step(2, "Click \".env file\"");
        var env = await DownloadExportAsync(() => export.Format(KeyValueExportMenu.DotEnv).ClickAsync(), ExpectSecretLeftOutToastAsync);
        await ExpectFileNameAsync(env, $"{fileName}.env");

        await Step(3, "Read the .env file");
        await Verify($"the file has the line \"{publicEnvKey}={model.Public.Value}\"", () => ExpectEnvLine(env, publicEnvKey, model.Public.Value));
        await Verify($"the file has no line of {secretEnvKey}", () => ExpectNoEnvLine(env, secretEnvKey));
        await ExpectNoSecretAsync(env, model.Secret);

        await Step(4, "Wait for the warning to close, then export \"Key/value document (JSON)\"");

        // The .env's warning has to close first: after the document's export no toast at all may show.
        await App.ExpectToastsGoneAsync();
        var json = await DownloadExportAsync(() => export.ExportAsync(KeyValueExportMenu.Document), App.ExpectNoToastAsync);
        await ExpectFileNameAsync(json, $"{fileName}.key-values.json");

        await Step(5, "Read the document");
        var level = ProtectionLevels.ApiName(model.Level);
        var items = await ReadDocumentAsync(json);
        await Verify($"the item {model.Public.Key} is Public with the value \"{model.Public.Value}\"", () => ExpectItem(items, model.Public.Key, "Public", model.Public.Value));
        await Verify($"the item {model.Secret.Key} is {level} without a value", () => ExpectItem(items, model.Secret.Key, level, null));
        await ExpectNoSecretAsync(json, model.Secret);

        await Step(6, "Export \"Flat JSON object\"");
        var flat = await DownloadExportAsync(() => export.ExportAsync(KeyValueExportMenu.FlatJson), ExpectSecretLeftOutToastAsync);
        await ExpectFileNameAsync(flat, $"{fileName}.flat.json");
        var values = FlatValues(flat);
        await Verify($"the file has \"{model.Public.Key}\": \"{model.Public.Value}\"", () => ExpectFlatValue(values, model.Public.Key, model.Public.Value));
        await Verify($"the file has no key {model.Secret.Key}", () => ExpectFlatValue(values, model.Secret.Key, null));
        await ExpectNoSecretAsync(flat, model.Secret);
    }

    // KV-IEX-06: Export with secret values on request.
    // In a disposable project (so the files carry no one else's secrets), "Include secret values" keeps the menu open
    // and stays checked between exports: every format then carries the secret's value and warns about it. A page load
    // unchecks it again. The two pairs and the secret's level come from the JSON model
    // (KeyValueImportExportTests.json).
    [Test]
    [MethodDataSource(nameof(ExportsWithSecrets))]
    [TestCase(195)]
    [UserRole(Role.Owner)]
    [DisposableProject]
    public async Task KeyValues_ExportWithSecrets_IncludesValues(KeyValuePublicAndSecretModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("k", PlatformData.KeyValueKey());
        Placeholders.Set("v", PlatformData.Slug("value"));
        Placeholders.Set("s", PlatformData.KeyValueKey());
        Placeholders.Set("w", PlatformData.Slug("secret"));
        var model = Fill(declared);
        var project = await CreateDisposableProjectAsync();
        var fileName = $"{project.Organization}-{project.Project}-{project.View}";

        var keyValues = new KeyValuesPage(App, project);
        await keyValues.OpenAsync();
        await keyValues.CreateAsync(model.Public.Key, model.Public.Value);
        await new KeyValueDetail(App, project, model.Public.Key).CloseAsync();
        await keyValues.CreateSecretAsync(model.Secret.Key, model.Secret.Value, model.Level);
        await new KeyValueDetail(App, project, model.Secret.Key).CloseAsync();

        await Step(1, "Click \"Export\", then \"Include secret values\"");
        var export = new KeyValueExportMenu(App);
        await export.OpenAsync();
        await export.IncludeSecretValues.ClickAsync();
        await Expect(export.IncludeSecretValues).ToHaveAttributeAsync("aria-checked", "true");
        await Expect(export.Menu).ToBeVisibleAsync();

        await Step(2, "Click \"Flat JSON object\"");
        var flat = await DownloadExportAsync(() => export.Format(KeyValueExportMenu.FlatJson).ClickAsync(), ExpectWithSecretsToastAsync);
        await ExpectFileNameAsync(flat, $"{fileName}.flat.json");
        var values = FlatValues(flat);
        await Verify($"the file has the key {model.Secret.Key} with the secret's value", () => ExpectFlatValue(values, model.Secret.Key, model.Secret.Value));
        await Verify($"the file has \"{model.Public.Key}\": \"{model.Public.Value}\"", () => ExpectFlatValue(values, model.Public.Key, model.Public.Value));

        await Step(3, "Wait for the toast to close, then click \"Export\"");

        // Each export's toast is awaited alone: the one before closes first.
        await App.ExpectToastsGoneAsync();
        await export.OpenAsync();
        await Expect(export.IncludeSecretValues).ToHaveAttributeAsync("aria-checked", "true");

        await Step(4, "Click \".env file\"");
        var env = await DownloadExportAsync(() => export.Format(KeyValueExportMenu.DotEnv).ClickAsync(), ExpectWithSecretsToastAsync);
        await ExpectFileNameAsync(env, $"{fileName}.env");
        var secretEnvKey = PlatformData.ToEnvKey(model.Secret.Key);
        await Verify($"the file has the line of {secretEnvKey} with the secret's value", () => ExpectEnvLine(env, secretEnvKey, model.Secret.Value));

        await Step(5, "Wait for the toast to close, then export \"Key/value document (JSON)\"");
        await App.ExpectToastsGoneAsync();
        var json = await DownloadExportAsync(() => export.ExportAsync(KeyValueExportMenu.Document), ExpectWithSecretsToastAsync);
        await ExpectFileNameAsync(json, $"{fileName}.key-values.json");
        var level = ProtectionLevels.ApiName(model.Level);
        var items = await ReadDocumentAsync(json);
        await Verify($"the item {model.Secret.Key} is {level} with the secret's value", () => ExpectItem(items, model.Secret.Key, level, model.Secret.Value));

        await Step(6, "Reload the page, click \"Export\"");
        await Page.ReloadAsync();
        await App.WaitForReadyAsync();
        await export.OpenAsync();
        await Expect(export.IncludeSecretValues).ToHaveAttributeAsync("aria-checked", "false");
    }

    // Runs the action of an export and checks the toasts it shows as soon as the download starts, before the file is
    // read (PlatformTest.DownloadAsync): a toast closes after about 5 seconds, and reading a download can take longer
    // than that on a loaded machine.
    private Task<DownloadedFile> DownloadExportAsync(Func<Task> action, Func<Task> expectToasts)
    {
        return DownloadAsync(action, _ => expectToasts(), DownloadTimeoutMs);
    }

    // The items of an exported key/value document, after a check of its format.
    private async Task<IReadOnlyList<JsonObject>> ReadDocumentAsync(DownloadedFile file)
    {
        IReadOnlyList<JsonObject> items = [];
        await Verify($"the document has the format \"{DocumentFormat}\"", () => { items = DocumentItems(file); });
        return items;
    }

    // The value of the secret is nowhere in the file, also not under another key.
    private Task ExpectNoSecretAsync(DownloadedFile file, KeyValueEntry secret)
    {
        return Verify($"the value of the secret {secret.Key} is nowhere in the file", () => ExpectAbsent(file, secret.Value));
    }

    // The warning about the test's only secret and its own description.
    private async Task ExpectSecretLeftOutToastAsync()
    {
        await Expect(App.Toast(LeftOutTitle)).ToBeVisibleAsync();
        await Expect(App.ToastDescriptionOf(LeftOutTitle)).ToHaveTextAsync(LeftOutDescription);
    }

    private async Task ExpectWithSecretsToastAsync()
    {
        await Expect(App.Toast(WithSecretsTitle)).ToBeVisibleAsync();
        await Expect(App.ToastDescriptionOf(WithSecretsTitle)).ToHaveTextAsync(WithSecretsDescription);
    }

    // The import's line (plan or result) shows the version it wrote, "v<n>".
    private static async Task ExpectVersionAsync(ILocator line, int version)
    {
        await Expect(line.GetByText($"v{version}", new() { Exact = true })).ToBeVisibleAsync();
    }
}
