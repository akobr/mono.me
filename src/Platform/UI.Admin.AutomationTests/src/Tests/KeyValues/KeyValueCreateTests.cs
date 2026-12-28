using System.Text.RegularExpressions;
using _42.Platform.UI.Admin.Automation.Pages;
using _42.Testing.UI.Automation;
using _42.Testing.UI.Automation.Runtime.TUnit;
using static Microsoft.Playwright.Assertions;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.KeyValues;

// Create: the New key dialog of the values store, a public key value read back, the key grammar and the size of the
// value, a key that exists already, and a secret reference with its Reference badge.
[Area(Area.KeyValues)]
public sealed partial class KeyValueCreateTests : PlatformTest
{
    // The message of the dialog for a key against the grammar or longer than 128 characters.
    private const string KeyGrammarError = "Use dot-separated segments of letters, digits and underscores (not starting with a digit), at most 128 characters.";

    // The model of KeyValues_CreateAndRead (JsonModels).
    public static IEnumerable<TestDataRow<KeyValuePairModel>> Creations()
        => JsonModels.Read<KeyValuePairModel>(typeof(KeyValueCreateTests), nameof(KeyValues_CreateAndRead));

    // The model of KeyValues_NewKeyInvalidInput_ShowsFieldErrors (JsonModels).
    public static IEnumerable<TestDataRow<KeyValueInvalidInputModel>> InvalidInputs()
        => JsonModels.Read<KeyValueInvalidInputModel>(typeof(KeyValueCreateTests), nameof(KeyValues_NewKeyInvalidInput_ShowsFieldErrors));

    // The model of KeyValues_NewKeyExistingName_ShowsKeyError (JsonModels).
    public static IEnumerable<TestDataRow<KeyValueChangeModel>> ExistingKeys()
        => JsonModels.Read<KeyValueChangeModel>(typeof(KeyValueCreateTests), nameof(KeyValues_NewKeyExistingName_ShowsKeyError));

    // The model of KeyValues_NewSecretReference_ShowsReferenceBadge (JsonModels).
    public static IEnumerable<TestDataRow<KeyValueReferenceModel>> References()
        => JsonModels.Read<KeyValueReferenceModel>(typeof(KeyValueCreateTests), nameof(KeyValues_NewSecretReference_ShowsReferenceBadge));

    // KV-CRE-01: Create a public key value and read it back.
    // A new public key value (its key "at_<runId>.<word>_<hex4>": the store allows no '-') opens its detail with the
    // value, the Public badge, version 1 and its binding, and its Versions tab has the first version as the current
    // one. The key and its value come from the JSON model (KeyValueCreateTests.json).
    [Test]
    [MethodDataSource(nameof(Creations))]
    [Elementary]
    [TestCase(4)]
    [UserRole(Role.Editor)]
    public async Task KeyValues_CreateAndRead(KeyValuePairModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("k", PlatformData.KeyValueKey());
        Placeholders.Set("v", PlatformData.Slug("value"));
        var model = Fill(declared);

        var keyValues = new KeyValuesPage(App, Routes);

        await Step(1, "Open the values store");
        await keyValues.OpenAsync();
        await Expect(keyValues.Search).ToHaveAttributeAsync("placeholder", "Search keys and public values");
        await Expect(keyValues.ExportButton).ToBeVisibleAsync();
        await Expect(keyValues.ImportButton).ToBeVisibleAsync();
        await Expect(keyValues.NewKeyButton).ToBeVisibleAsync();

        await Step(2, "Click \"New key\"");
        await keyValues.OpenNewKeyAsync();
        await Expect(keyValues.NewKeyDialog).ToHaveAccessibleDescriptionAsync($"In {Routes.Organization}/{Routes.Project}, view {Routes.View}.");
        await Expect(keyValues.NewKeyLevel).ToHaveTextAsync("Public");
        await Expect(keyValues.NewKeyContentType).ToHaveTextAsync("Text");

        await Step(3, "Fill \"Key\" and \"Value\", click \"Create\"");
        await keyValues.NewKeyName.FillAsync(model.Key);
        await keyValues.NewKeyValue.FillAsync(model.Value);
        await keyValues.CreateButton.ClickAsync();
        await Expect(keyValues.NewKeyDialog).ToBeHiddenAsync();
        await App.ExpectAtAsync(Routes.KeyValue(model.Key));

        await Step(4, "Look at the \"Value\" tab");
        var detail = new KeyValueDetail(App, Routes, model.Key);
        await Expect(detail.Heading).ToBeVisibleAsync();
        await Expect(keyValues.Value(model.Key)).ToHaveValueAsync(model.Value);
        await Expect(detail.LevelBadge).ToHaveTextAsync("Public");
        await Expect(detail.Version).ToHaveTextAsync("v1");
        await Expect(detail.Binding).ToHaveTextAsync($"@{detail.Key}");

        await Step(5, "Click the \"Versions\" tab");
        await keyValues.OpenVersionsAsync(model.Key);
        await Expect(keyValues.CurrentVersion).ToContainTextAsync("v1(current)");
        await Expect(detail.Versions.Cell(1, "Version")).ToHaveTextAsync("v1(current)");
        await Expect(detail.Versions.Cell(1, "Level")).ToHaveTextAsync("Public");
        await Expect(detail.Versions.Cell(1, "Expires")).ToHaveTextAsync("—");
    }

    // KV-CRE-02: New key validates the key grammar and the value size.
    // The dialog refuses an empty key, a key against the grammar (a digit first, a '-', an empty segment) and one of 129
    // characters, then a value one byte over 24,576, in the browser and with the dialog open; after Cancel the key does
    // not exist, and its URL shows "Not found", also after Retry. The keys and the two lengths come from the JSON model
    // (KeyValueCreateTests.json).
    [Test]
    [MethodDataSource(nameof(InvalidInputs))]
    [TestCase(15)]
    [UserRole(Role.Editor)]
    public async Task KeyValues_NewKeyInvalidInput_ShowsFieldErrors(KeyValueInvalidInputModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("k", PlatformData.KeyValueKey());
        var model = Fill(declared);
        var tooLongKey = "at_x.".PadRight(model.TooLongKeyLength, 'k');

        var keyValues = new KeyValuesPage(App, Routes);

        await Step(1, "Open the values store, click \"New key\", then \"Create\" with an empty key");
        await keyValues.OpenAsync();
        await keyValues.OpenNewKeyAsync();
        await keyValues.CreateButton.ClickAsync();
        await keyValues.ExpectNewKeyErrorAsync(keyValues.NewKeyName, "Enter a key.");
        await Expect(keyValues.NewKeyDialog).ToBeVisibleAsync();

        foreach (var invalid in new[] { model.LeadingDigit, model.Hyphen, model.EmptySegment, tooLongKey })
        {
            if (invalid == model.LeadingDigit)
            {
                await Step(2, "Enter the key \"1st.key\", click \"Create\"");
            }
            else if (invalid == model.Hyphen)
            {
                await Step(3, "Enter the keys \"db-password\" and \"a..b\", click \"Create\" each time");
            }
            else if (invalid == tooLongKey)
            {
                await Step(4, "Enter a key of 129 characters, click \"Create\"");
            }

            await keyValues.NewKeyName.FillAsync(invalid);
            await keyValues.CreateButton.ClickAsync();
            await keyValues.ExpectNewKeyErrorAsync(keyValues.NewKeyName, KeyGrammarError);
            await Expect(keyValues.NewKeyDialog).ToBeVisibleAsync();
        }

        await Step(5, "Enter a valid key and a value of 24,577 characters, click \"Create\"");
        await keyValues.NewKeyName.FillAsync(model.Key);
        await keyValues.NewKeyValue.FillAsync(new string('x', model.TooLongValueLength));
        await keyValues.CreateButton.ClickAsync();
        await keyValues.ExpectNewKeyErrorAsync(keyValues.NewKeyValue, "The value is longer than 24576 bytes.");
        await keyValues.ExpectNoNewKeyErrorAsync(keyValues.NewKeyName);
        await Expect(keyValues.NewKeyDialog).ToBeVisibleAsync();

        await Step(6, "Click \"Cancel\"");
        await keyValues.NewKeyCancelButton.ClickAsync();
        await Expect(keyValues.NewKeyDialog).ToBeHiddenAsync();
        await App.ExpectAtAsync(Routes.KeyValues);

        await Step(7, "Open the key's page by URL");
        var detail = new KeyValueDetail(App, Routes, model.Key);
        await detail.OpenAsync();
        await ExpectNotFoundAsync(detail);

        await Step(8, "Click \"Retry\"");
        await detail.RetryButton.ClickAsync();
        await ExpectNotFoundAsync(detail);
    }

    // KV-CRE-03: New key with the name of an existing key shows a field error.
    // New key sends ExpectedVersion 0, so a key that exists already, also in upper case (keys are unique regardless
    // of case), is refused with an error under Key and the dialog stays open; the key keeps its value and its only
    // version. The key and the two values come from the JSON model (KeyValueCreateTests.json).
    [Test]
    [MethodDataSource(nameof(ExistingKeys))]
    [TestCase(45)]
    [UserRole(Role.Editor)]
    public async Task KeyValues_NewKeyExistingName_ShowsKeyError(KeyValueChangeModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        const string existsError = "This key exists already; open it to change its value.";
        Placeholders.Set("k", PlatformData.KeyValueKey());
        Placeholders.Set("a", PlatformData.Slug("value"));
        Placeholders.Set("b", PlatformData.Slug("value"));
        var model = Fill(declared);

        var keyValues = new KeyValuesPage(App, Routes);
        await keyValues.OpenAsync();
        await keyValues.CreateAsync(model.Key, model.Value);

        var detail = new KeyValueDetail(App, Routes, model.Key);

        await Step(1, "Close the detail");
        await detail.CloseAsync();
        await Expect(detail.Region).ToBeHiddenAsync();

        await Step(2, "Click \"New key\", fill the existing key and a value, click \"Create\"");
        await keyValues.OpenNewKeyAsync();
        await keyValues.NewKeyName.FillAsync(model.Key);
        await keyValues.NewKeyValue.FillAsync(model.NewValue);
        await keyValues.CreateButton.ClickAsync();
        await keyValues.ExpectNewKeyErrorAsync(keyValues.NewKeyName, existsError);
        await Expect(keyValues.NewKeyDialog).ToBeVisibleAsync();

        await Step(3, "Change \"Key\" to upper case, click \"Create\"");

        // The changed key is valid, so the dialog drops the error before it asks the API again.
        await keyValues.NewKeyName.FillAsync(model.Key.ToUpperInvariant());
        await keyValues.ExpectNoNewKeyErrorAsync(keyValues.NewKeyName);
        await keyValues.CreateButton.ClickAsync();
        await keyValues.ExpectNewKeyErrorAsync(keyValues.NewKeyName, existsError);
        await Expect(keyValues.NewKeyDialog).ToBeVisibleAsync();

        await Step(4, "Click \"Cancel\", open the key by URL");
        await keyValues.NewKeyCancelButton.ClickAsync();
        await Expect(keyValues.NewKeyDialog).ToBeHiddenAsync();
        await detail.OpenAsync();
        await Expect(detail.Value).ToHaveValueAsync(model.Value);
        await Expect(detail.Version).ToHaveTextAsync("v1");

        await Step(5, "Click \"Versions\"");
        await detail.OpenVersionsAsync();
        await Expect(detail.Versions.Row(1)).ToBeVisibleAsync();
        await Expect(detail.Versions.Rows).ToHaveCountAsync(1);
        await Expect(detail.Versions.Cell(1, "Version")).ToHaveTextAsync("v1(current)");
    }

    // KV-CRE-04: A secret reference is validated and shows the Reference badge.
    // The content type "Secret reference" asks for a Key Vault reference: the API refuses another value, and the dialog
    // refuses a reference with a secret level before it asks the API. A public reference gets the Reference badge, its
    // content type and its help, and the plain binding. The key, the content type and the two values come from the JSON
    // model (KeyValueCreateTests.json).
    [Test]
    [MethodDataSource(nameof(References))]
    [TestCase(47)]
    [UserRole(Role.Secrets)]
    public async Task KeyValues_NewSecretReference_ShowsReferenceBadge(KeyValueReferenceModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("k", PlatformData.KeyValueKey());
        Placeholders.Set("r", PlatformData.SecretReference());
        var model = Fill(declared);

        var keyValues = new KeyValuesPage(App, Routes);

        await Step(1, "Open the values store, click \"New key\", pick \"Secret reference\" in \"Content type\"");
        await keyValues.OpenAsync();
        await keyValues.OpenNewKeyAsync();
        await App.PickOptionAsync(keyValues.NewKeyContentType, model.ContentType);
        await Expect(keyValues.NewKeyText("kv://<vault>/<name> or https://<vault>.vault.azure.net/secrets/<name>")).ToBeVisibleAsync();
        await Expect(keyValues.NewKeyValue).ToHaveAttributeAsync("placeholder", "kv://my-vault/db-password");

        await Step(2, "Fill \"Key\" and the value \"not-a-ref\", click \"Create\"");
        await keyValues.NewKeyName.FillAsync(model.Key);
        await keyValues.NewKeyValue.FillAsync(model.NoReference);
        await keyValues.CreateButton.ClickAsync();
        await keyValues.ExpectNewKeyErrorAsync(keyValues.NewKeyValue, SecretReferenceMessage());
        await Expect(keyValues.NewKeyDialog).ToBeVisibleAsync();

        await Step(3, "Switch \"Secret\" on, fill a reference, click \"Create\"");
        await keyValues.NewKeySecret.SetCheckedAsync(true);
        await Expect(keyValues.NewKeyLevel).Not.ToHaveTextAsync("Public");
        await keyValues.NewKeyValue.FillAsync(model.Reference);
        await keyValues.CreateButton.ClickAsync();
        await keyValues.ExpectNewKeyErrorAsync(keyValues.NewKeyContentType, "A reference is a public pair; the platform never resolves it.");
        await Expect(keyValues.NewKeyDialog).ToBeVisibleAsync();

        await Step(4, "Switch \"Secret\" off, click \"Create\"");
        await keyValues.NewKeySecret.SetCheckedAsync(false);
        await Expect(keyValues.NewKeyLevel).ToHaveTextAsync("Public");
        await keyValues.CreateButton.ClickAsync();
        await Expect(keyValues.NewKeyDialog).ToBeHiddenAsync();
        await App.ExpectAtAsync(Routes.KeyValue(model.Key));

        var detail = new KeyValueDetail(App, Routes, model.Key);
        await Expect(detail.LevelBadge).ToHaveTextAsync("Reference");
        await Expect(detail.ContentType).ToHaveTextAsync("application/vnd.2s.secret-reference");
        await Expect(detail.Value).ToHaveValueAsync(model.Reference);

        await Step(5, "Look at the value and the binding");
        await Expect(detail.Text("A reference to a secret in your own Key Vault; the application resolves it with its own identity.")).ToBeVisibleAsync();
        await Expect(detail.Binding).ToHaveTextAsync($"@{detail.Key}");
    }

    private async Task ExpectNotFoundAsync(KeyValueDetail detail)
    {
        await Expect(detail.NotFoundAlert).ToBeVisibleAsync();
        await Expect(detail.NotFoundDescription).ToHaveTextAsync($"The key '{detail.Key}' does not exist in view '{Routes.View}'.");
        await Expect(detail.RetryButton).ToBeVisibleAsync();
    }

    // The API's refusal of a value that is no Key Vault reference: the mock's "'…' is not a Key Vault secret reference
    // (…)", the API's "The secret reference is not valid: …".
    [GeneratedRegex("secret reference", RegexOptions.IgnoreCase)]
    private static partial Regex SecretReferenceMessage();
}
