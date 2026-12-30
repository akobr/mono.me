using _42.Platform.UI.Admin.Automation.Pages;
using _42.Testing.UI.Automation;
using _42.Testing.UI.Automation.Runtime.TUnit;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Access;

// Machines: API key machines with New machine's presets and scope rules per role, the one-time credentials, Reset,
// Delete with the typed id, the machine detail and the annotation restriction (in a disposable project), and the
// limits of a Contributor and a Reader. What a test creates and does not delete itself, its cleanup deletes.
[Area(Area.Access)]
public sealed class MachineTests : PlatformTest
{
    // Every scope of New machine, in its order: the runtime scopes, then the management scopes.
    private static readonly string[] AllScopes =
    [
        "Annotation.Read", "Annotation.Write", "Configuration.Read", "Configuration.Write", "Secrets.Read", "Secrets.Write",
        "Configuration.Transfer", "Schema.Write", "Template.Write", "Annotation.Manage", "KeyValue.Manage",
    ];

    // The machines a test created (in the project of its routes), deleted in CleanUpAsync while listed.
    private readonly List<(AppRoutes Routes, string Id)> createdMachines = [];

    // The model of Machines_CreateApiKey_ShowsCredentialsOnce (JsonModels).
    public static IEnumerable<TestDataRow<MachineModel>> CreatedMachines()
        => JsonModels.Read<MachineModel>(typeof(MachineTests), nameof(Machines_CreateApiKey_ShowsCredentialsOnce));

    // The model of Machines_ResetApiKey_ShowsNewKey (JsonModels).
    public static IEnumerable<TestDataRow<MachineModel>> ResetMachines()
        => JsonModels.Read<MachineModel>(typeof(MachineTests), nameof(Machines_ResetApiKey_ShowsNewKey));

    // The model of Machines_ManagementAndSecretsScopes_ShowOnDetail (JsonModels).
    public static IEnumerable<TestDataRow<ElevatedMachineModel>> ElevatedMachines()
        => JsonModels.Read<ElevatedMachineModel>(typeof(MachineTests), nameof(Machines_ManagementAndSecretsScopes_ShowOnDetail));

    // The model of Machines_Contributor_GivesRuntimeScopesOnly (JsonModels).
    public static IEnumerable<TestDataRow<PresetMachineModel>> ContributorMachines()
        => JsonModels.Read<PresetMachineModel>(typeof(MachineTests), nameof(Machines_Contributor_GivesRuntimeScopesOnly));

    // The model of Machines_Contributor_CannotResetElevatedMachines (JsonModels).
    public static IEnumerable<TestDataRow<SeededMachinesModel>> SeededMachines()
        => JsonModels.Read<SeededMachinesModel>(typeof(MachineTests), nameof(Machines_Contributor_CannotResetElevatedMachines));

    // The model of Machines_AnnotationRestriction_ShowsKey (JsonModels).
    public static IEnumerable<TestDataRow<RestrictedMachineModel>> RestrictedMachines()
        => JsonModels.Read<RestrictedMachineModel>(typeof(MachineTests), nameof(Machines_AnnotationRestriction_ShowsKey));

    // ACC-MCH-01: Create an API key machine, store its one-time credentials and delete it.
    // New machine starts from Runtime reader; Create shows the id and the API key once, in a dialog that neither Escape
    // nor a click outside closes; Copy copies the key with the secret's toast, the snippets carry it, the row lists the
    // machine, and Delete with the typed id removes it. The credential kind comes from the JSON model (MachineTests.json).
    [Test]
    [MethodDataSource(nameof(CreatedMachines))]
    [TestCase(132)]
    [UserRole(Role.Editor)]
    public async Task Machines_CreateApiKey_ShowsCredentialsOnce(MachineModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        await InstallClipboardRecorderAsync();

        var machines = new MachinesPage(App, Routes);
        await Step(1, "Open the Machines page and click \"New machine\"");
        await machines.OpenAsync();
        var create = await machines.OpenCreateDialogAsync();
        await Expect(create.Scope("Annotation.Read")).ToBeCheckedAsync();
        await Expect(create.Scope("Configuration.Read")).ToBeCheckedAsync();

        await Step(2, "Pick \"ApiKey\" in \"Credential kind\" and click \"Create\"");
        await create.PickCredentialKindAsync(model.CredentialKind);
        var secret = await create.CreateAsync();
        var id = await secret.IdAsync();
        createdMachines.Add((Routes, id));
        await Expect(secret.Root).ToHaveAccessibleDescriptionAsync(OneTimeSecretDialog.DescriptionText);
        await Expect(secret.ShownOnlyOnce).ToBeVisibleAsync();
        await Expect(secret.DiscardHint).ToHaveTextAsync("Closing this dialog discards them; a reset issues new ones.");
        var key = await secret.ApiKeyAsync();

        await Step(3, "Press Escape and click outside the dialog");
        await Page.Keyboard.PressAsync("Escape");
        await Page.Mouse.ClickAsync(5, 5);
        await Expect(secret.Root).ToBeVisibleAsync();
        await Expect(secret.CloseButton).ToHaveCountAsync(0);
        await Expect(secret.DoneButton).ToBeDisabledAsync();

        await Step(4, "Click \"Copy\" next to the API key");
        await secret.CopyApiKeyButton.ClickAsync();
        await Expect(App.Toast("The clipboard contains a secret")).ToBeVisibleAsync();
        await Expect(App.Notifications.GetByText("Paste it where it belongs, then clear the clipboard.", new() { Exact = true }).Last).ToBeVisibleAsync();
        await Because("the copied text is the API key that the dialog shows");
        await WaitForCopiedTextAsync(key);

        await Step(5, "Expand \"Ready-to-paste snippets\"");
        await secret.SnippetsSummary.ClickAsync();
        await Because("the curl snippet has the API key that the dialog shows");
        await Expect(secret.Snippet("curl")).ToContainTextAsync($"Authorization: ApiKey {key}");
        await Because("the .env snippet has the API key that the dialog shows");
        await Expect(secret.Snippet(".env")).ToContainTextAsync($"STORYTELLER_API_KEY={key}");

        await Step(6, "Tick \"I have stored these credentials\" and click \"Done\"");
        await secret.AcknowledgeAsync();
        await Expect(machines.ScopeBadges(id)).ToHaveTextAsync(["Annotation.Read", "Configuration.Read"]);
        await Expect(machines.MachineCell(id, "Annotation")).ToHaveTextAsync("any");
        await Expect(machines.MachineCell(id, "Credentials")).ToHaveTextAsync("API key");
        await Expect(machines.ResetButton(id)).ToBeVisibleAsync();
        await Expect(machines.DeleteButton(id)).ToBeVisibleAsync();

        await Step(7, "Delete the machine with its typed id");
        var delete = machines.DeleteDialog(id);
        await machines.DeleteButton(id).ClickAsync();
        await Expect(delete.Root.GetByRole(AriaRole.Textbox, new() { Name = $"Type {id} to confirm", Exact = true })).ToBeVisibleAsync();
        await delete.TypeConfirmationAsync(id);
        await delete.ConfirmAsync("Delete");
        await Expect(App.Toast($"Machine {id} deleted")).ToBeVisibleAsync();
        await Expect(machines.MachineRow(id)).ToHaveCountAsync(0);
        createdMachines.Remove((Routes, id));
    }

    // ACC-MCH-02: Reset replaces the API key, and Delete needs the exact id.
    // Reset asks first and then shows a new API key once, without a certificate; Delete stays disabled until the
    // typed text is exactly the id, Cancel keeps the machine, and the exact id deletes it. The machine's credential kind
    // comes from the JSON model (MachineTests.json).
    [Test]
    [MethodDataSource(nameof(ResetMachines))]
    [TestCase(135)]
    [UserRole(Role.Editor)]
    public async Task Machines_ResetApiKey_ShowsNewKey(MachineModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        var machines = new MachinesPage(App, Routes);
        await machines.OpenAsync();
        var (id, key) = await machines.CreateMachineAsync(model.CredentialKind, created => createdMachines.Add((Routes, created)));

        await Step(1, "Click \"Reset\" in the machine's row");
        var reset = machines.ResetDialog(id);
        await machines.ResetButton(id).ClickAsync();
        await reset.ExpectOpenAsync();
        await Expect(reset.Root).ToHaveAccessibleDescriptionAsync("The current secret of this machine stops working at once; a certificate keeps working. The new secret is shown once.");
        await Step(2, "Click \"Reset credentials\"");
        await reset.ConfirmAsync("Reset credentials");

        var renewed = await OneTimeSecretDialog.WaitForAsync(App, OneTimeSecretDialog.ResetTitle);
        await Expect(renewed.Root).ToBeVisibleAsync();
        var newKey = await renewed.ApiKeyAsync();
        await Verify("the new API key differs from the first one", async () => await Assert.That(newKey).IsNotEqualTo(key));
        await Expect(renewed.DownloadPfxButton).ToHaveCountAsync(0);
        await Step(3, "Tick \"I have stored these credentials\" and click \"Done\"");
        await renewed.AcknowledgeAsync();
        await Expect(machines.MachineCell(id, "Credentials")).ToHaveTextAsync("API key");

        await Step(4, "Click the machine's \"Delete\"");
        var delete = machines.DeleteDialog(id);
        await machines.DeleteButton(id).ClickAsync();
        await delete.ExpectOpenAsync();
        await Expect(delete.Root).ToHaveAccessibleDescriptionAsync("The machine loses access immediately.");
        await Expect(delete.Button("Delete")).ToBeDisabledAsync();
        await Step(5, "Type the id without its last character");
        await delete.TypeConfirmationAsync(id[..^1]);
        await Expect(delete.Button("Delete")).ToBeDisabledAsync();
        await Step(6, "Click \"Cancel\"");
        await delete.CancelAsync();
        await Expect(machines.MachineRow(id)).ToBeVisibleAsync();

        await Step(7, "Click \"Delete\" again, type the exact id and click \"Delete\"");
        await machines.DeleteButton(id).ClickAsync();
        await delete.TypeConfirmationAsync(id);
        await delete.ConfirmAsync("Delete");
        await Expect(App.Toast($"Machine {id} deleted")).ToBeVisibleAsync();
        await Expect(machines.MachineRow(id)).ToHaveCountAsync(0);
        createdMachines.Remove((Routes, id));
    }

    // ACC-MCH-03: Presets and scope rules of New machine.
    // An Administrator's presets replace the scopes (Git sync with its management scopes, but not KeyValue.Manage); a
    // write scope brings its read scope and loses it with it; without a runtime scope Create is disabled; every open
    // starts from Runtime reader again. Creates nothing.
    [Test]
    [TestCase(139)]
    [NoInputModel("It only clicks the presets and the scope checkboxes of New machine, which it cancels.")]
    [UserRole(Role.Admin)]
    public async Task Machines_Presets_ReplaceScopes()
    {
        var machines = new MachinesPage(App, Routes);
        await machines.OpenAsync();
        await Step(1, "Click \"New machine\"");
        var create = await machines.OpenCreateDialogAsync();
        await Expect(create.Presets).ToBeVisibleAsync();
        await Expect(create.PresetsHint).ToBeVisibleAsync();
        await ExpectScopesAsync(create, "Annotation.Read", "Configuration.Read");

        await Step(2, "Click \"CI writer\"");
        await create.Preset("CI writer").ClickAsync();
        await ExpectScopesAsync(create, "Annotation.Read", "Annotation.Write", "Configuration.Read", "Configuration.Write");

        await Step(3, "Click \"Git sync\"");
        await create.Preset("Git sync").ClickAsync();
        await ExpectScopesAsync(
            create,
            "Annotation.Read",
            "Annotation.Write",
            "Configuration.Read",
            "Configuration.Write",
            "Configuration.Transfer",
            "Schema.Write",
            "Template.Write",
            "Annotation.Manage");

        await Step(4, "Click \"Runtime reader\", then check \"Annotation.Write\"");
        await create.Preset("Runtime reader").ClickAsync();
        await create.Scope("Annotation.Write").CheckAsync();
        await ExpectScopesAsync(create, "Annotation.Read", "Annotation.Write", "Configuration.Read");

        await Step(5, "Uncheck \"Annotation.Read\"");
        await create.Scope("Annotation.Read").UncheckAsync();
        await ExpectScopesAsync(create, "Configuration.Read");

        await Step(6, "Uncheck \"Configuration.Read\"");
        await create.Scope("Configuration.Read").UncheckAsync();
        await Expect(create.NoRuntimeScope).ToBeVisibleAsync();
        await Expect(create.CreateButton).ToBeDisabledAsync();

        await Step(7, "Click \"Cancel\" and open \"New machine\" again");
        await create.CancelButton.ClickAsync();
        await Expect(create.Root).ToBeHiddenAsync();
        await machines.OpenCreateDialogAsync();
        await ExpectScopesAsync(create, "Annotation.Read", "Configuration.Read");
    }

    // ACC-MCH-04: A machine with management and secrets scopes, and its detail panel.
    // Backup plus Secrets.Write (which brings Secrets.Read) gives runtime, secrets and management scopes; the detail
    // describes them, opens beside the list from 768 px (full screen on a phone) and closes back to the list; an unknown
    // machine's detail shows Not found. The preset, the added scope, the credential kind and the unknown id come from the
    // JSON model (MachineTests.json).
    [Test]
    [MethodDataSource(nameof(ElevatedMachines))]
    [TestCase(141)]
    [UserRole(Role.Admin)]
    public async Task Machines_ManagementAndSecretsScopes_ShowOnDetail(ElevatedMachineModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        // A GUID: a deployed target may refuse another id with 400 instead of 404.
        Placeholders.Set("unknown", Guid.NewGuid().ToString());
        var model = Fill(declared);

        var machines = new MachinesPage(App, Routes);
        await machines.OpenAsync();
        await Step(1, "Click \"New machine\", then the preset \"Backup\"");
        var create = await machines.OpenCreateDialogAsync();
        await create.Preset(model.Preset).ClickAsync();
        await ExpectScopesAsync(create, "Annotation.Read", "Configuration.Read", "Configuration.Transfer");

        await Step(2, "Check \"Secrets.Write\"");
        await create.Scope(model.AddedScope).CheckAsync();
        await Expect(create.Scope("Secrets.Read")).ToBeCheckedAsync();

        await Step(3, "Click \"Create\", tick \"I have stored these credentials\" and click \"Done\"");
        await create.PickCredentialKindAsync(model.CredentialKind);
        var secret = await create.CreateAsync();
        var id = await secret.IdAsync();
        createdMachines.Add((Routes, id));
        await secret.AcknowledgeAsync();
        await Expect(machines.ScopeBadges(id)).ToHaveTextAsync(["Annotation.Read", "Configuration.Read", "Secrets.Read", "Secrets.Write", "Configuration.Transfer"]);

        await Step(4, "Click the machine's id link");
        var detail = await machines.OpenMachineAsync(id);
        await Step(5, "Read the detail");
        await Expect(detail.Value("Runtime scopes").Locator("[data-slot='label']")).ToHaveTextAsync(["Annotation.Read", "Configuration.Read", "Secrets.Read", "Secrets.Write"]);
        await Expect(detail.ScopeDescription("Runtime scopes", "Secrets.Write")).ToHaveTextAsync("Writes key/value secrets, when the project gives its secrets to this kind of machine. Needs Configuration.Write as well.");
        await Expect(detail.Value("Management scopes").Locator("[data-slot='label']")).ToHaveTextAsync(["Configuration.Transfer"]);
        await Expect(detail.Value("Annotation")).ToHaveTextAsync("any annotation");
        await Expect(detail.Value("Credentials")).ToHaveTextAsync("API key");

        await Step(6, "Look at the panel's header");

        // The detail's mode follows the viewport: the list stays beside the overlay from 768 px.
        var width = Page.ViewportSize?.Width ?? int.MaxValue;
        if (width >= DetailPanel.OverlayWidth)
        {
            await detail.Panel.ExpectModeAsync(DetailPanel.OverlayMode);
            await Expect(machines.MachinesTable).ToBeVisibleAsync();
            await Expect(detail.Panel.FullScreenButton).ToBeVisibleAsync();
            if (width >= DetailPanel.PinnedWidth)
            {
                await Because($"the page is {width} pixels wide, and a detail can be pinned from {DetailPanel.PinnedWidth}");
                await Expect(detail.Panel.PinButton).ToBeVisibleAsync();
            }
            else
            {
                await Expect(detail.Panel.PinButton).ToHaveCountAsync(0);
            }
        }
        else
        {
            await detail.Panel.ExpectModeAsync(DetailPanel.FullMode);
            await Expect(machines.MachinesTable).ToBeHiddenAsync();
            await Expect(detail.Panel.FullScreenButton).ToHaveCountAsync(0);
            await Expect(detail.Panel.PinButton).ToHaveCountAsync(0);
        }

        await Step(7, "Click \"Close\"");
        await detail.CloseAsync();
        await Expect(machines.MachinesTable).ToBeVisibleAsync();

        await Step(8, "Open the detail of an unknown machine");
        var unknown = machines.Detail(model.UnknownId);
        await unknown.OpenAsync();
        await Expect(unknown.NotFound).ToBeVisibleAsync();
        await Expect(unknown.RetryButton).ToBeVisibleAsync();
    }

    // ACC-MCH-05: A Contributor gives neither management nor secrets scopes.
    // A Contributor's Machines page has New machine but no Administrator sections; New machine disables the secrets and
    // management scopes and the presets with them, and a CI writer machine is created with Reset and Delete. The
    // machine's preset and credential kind come from the JSON model (MachineTests.json).
    [Test]
    [MethodDataSource(nameof(ContributorMachines))]
    [TestCase(160)]
    [UserRole(Role.Contributor)]
    public async Task Machines_Contributor_GivesRuntimeScopesOnly(PresetMachineModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        var machines = new MachinesPage(App, Routes);
        await Step(1, "Open the Machines page");
        await machines.OpenAsync();
        await Expect(machines.NewMachineButton).ToBeVisibleAsync();
        await Expect(machines.SharedCertificates.Root).ToHaveCountAsync(0);
        await Expect(machines.TrustedIssuers.Root).ToHaveCountAsync(0);

        await Step(2, "Click \"New machine\"");
        var create = await machines.OpenCreateDialogAsync();
        await Expect(create.ManagementScopesHelp).ToBeVisibleAsync();
        await Expect(create.SecretsScopesHelp).ToBeVisibleAsync();
        await Step(3, "Look at the scopes");
        foreach (var scope in new[] { "Secrets.Read", "Secrets.Write", "Configuration.Transfer", "Schema.Write", "Template.Write", "Annotation.Manage", "KeyValue.Manage" })
        {
            await Expect(create.Scope(scope)).ToBeDisabledAsync();
        }

        foreach (var scope in new[] { "Annotation.Read", "Annotation.Write", "Configuration.Read", "Configuration.Write" })
        {
            await Expect(create.Scope(scope)).ToBeEnabledAsync();
        }

        await Step(4, "Look at the presets");
        foreach (var preset in new[] { "Runtime with secrets", "Git sync", "Backup", "Schema deployer" })
        {
            await Expect(create.Preset(preset)).ToBeDisabledAsync();
        }

        await Expect(create.Preset("Runtime reader")).ToBeEnabledAsync();
        await Expect(create.Preset("CI writer")).ToBeEnabledAsync();

        await Step(5, "Create a \"CI writer\" machine and click \"Done\"");
        await create.Preset(model.Preset).ClickAsync();
        await create.PickCredentialKindAsync(model.CredentialKind);
        var secret = await create.CreateAsync();
        var id = await secret.IdAsync();
        createdMachines.Add((Routes, id));
        await secret.AcknowledgeAsync();
        await Expect(machines.ScopeBadges(id)).ToHaveTextAsync(["Annotation.Read", "Annotation.Write", "Configuration.Read", "Configuration.Write"]);
        await Expect(machines.ResetButton(id)).ToBeVisibleAsync();
        await Expect(machines.DeleteButton(id)).ToBeVisibleAsync();
    }

    // ACC-MCH-06: A Contributor can neither reset nor delete machines with elevated scopes.
    // In the mock's acme/shipping, machines an Owner added with a management or a secrets scope have neither Reset nor
    // Delete for the Contributor, and the Federated one has Setup but no Edit rules; the runtime-only machine has both,
    // and its Delete works. The machines come from the JSON model (MachineTests.json).
    [Test]
    [MethodDataSource(nameof(SeededMachines))]
    [TestCase(161)]
    [UserRole(Role.Contributor)]
    [MockOnly("machines with elevated scopes, added to acme/shipping through window.storytellerMock.addMachine as its Owner would")]
    public async Task Machines_Contributor_CannotResetElevatedMachines(SeededMachinesModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("runtime", PlatformData.MachineName());
        Placeholders.Set("transfer", PlatformData.MachineName());
        Placeholders.Set("secrets", PlatformData.MachineName());
        Placeholders.Set("federated", PlatformData.MachineName());
        Placeholders.Set("repository", PlatformData.Slug());
        var model = Fill(declared);
        var (runtime, transfer, secrets, federated) = (model.Runtime.Id, model.Transfer.Id, model.Secrets.Id, model.Federated.Id);

        var machines = new MachinesPage(App, Routes);
        await machines.OpenAsync();

        var origin = new Uri(Page.Url).GetLeftPart(UriPartial.Authority);
        foreach (var machine in new[] { model.Runtime, model.Transfer, model.Secrets })
        {
            await MockApi.AddMachineAsync(new { machine.Id, ObjectId = machine.Id, machine.Scopes, machine.CredentialKind });
        }

        await MockApi.AddMachineAsync(new
        {
            Id = federated,
            ObjectId = federated,
            AccessKey = string.Empty,
            model.Federated.Scopes,
            model.Federated.CredentialKind,
            FederationRules = new[]
            {
                new { model.Federated.Issuer, Audience = $"{origin}/api/v1/{Routes.Organization}/{Routes.Project}/access/token", model.Federated.Subject },
            },
        });
        await Step(1, "Open the Machines page of acme/shipping");
        await machines.OpenAsync();

        await Expect(machines.ResetButton(runtime)).ToBeVisibleAsync();
        await Expect(machines.DeleteButton(runtime)).ToBeVisibleAsync();

        await Step(2, "Look at the row with \"Configuration.Transfer\"");
        await Expect(machines.MachineRow(transfer)).ToContainTextAsync("Configuration.Transfer");
        await Expect(machines.ResetButton(transfer)).ToHaveCountAsync(0);
        await Expect(machines.DeleteButton(transfer)).ToHaveCountAsync(0);

        await Step(3, "Look at the row with \"Secrets.Read\"");
        await Expect(machines.MachineRow(secrets)).ToContainTextAsync("Secrets.Read");
        await Expect(machines.ResetButton(secrets)).ToHaveCountAsync(0);
        await Expect(machines.DeleteButton(secrets)).ToHaveCountAsync(0);

        await Step(4, "Open the Federated machine's detail");
        var detail = await machines.OpenMachineAsync(federated);
        await Expect(detail.SetupButton).ToBeVisibleAsync();
        await Expect(detail.EditRulesButton).ToHaveCountAsync(0);

        await Step(5, "Click \"Close\", then delete the runtime-only machine");
        await detail.CloseAsync();
        await machines.DeleteMachineAsync(runtime);
        await Expect(machines.MachineRow(transfer)).ToHaveCountAsync(1);
    }

    // ACC-MCH-07: A machine restricted to an annotation.
    // In a disposable project, a responsibility created with Bulk create in the default view is the only option of New
    // machine's "Annotation key"; the machine created with it shows the key in its row and on its detail. The key and the
    // credential kind come from the JSON model (MachineTests.json).
    [Test]
    [MethodDataSource(nameof(RestrictedMachines))]
    [TestCase(162)]
    [UserRole(Role.Owner)]
    [DisposableProject]
    public async Task Machines_AnnotationRestriction_ShowsKey(RestrictedMachineModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        var project = await CreateDisposableProjectAsync();
        Placeholders.Set("r", PlatformData.AnnotationPart());
        var model = Fill(declared);
        var key = model.Annotation;

        await Step(1, "Bulk create the annotation in the project's default view");
        var bulk = await new AnnotationsPage(App, project).OpenBulkCreateAsync();
        await bulk.EnterKeysAsync(key);
        await bulk.CreateAsync(1);
        await Expect(bulk.Result).ToHaveTextAsync("Created 1 annotation.");
        await Expect(bulk.CreatedRow(key)).ToContainTextAsync("From the list");
        await Step(2, "Click \"Done\", click \"New machine\" and type the key into \"Annotation key\"");
        await bulk.CloseAsync();

        var machines = new MachinesPage(App, project);
        await machines.OpenAsync();
        var create = await machines.OpenCreateDialogAsync();
        await create.AnnotationKey.ClickAsync();
        await create.AnnotationKey.PressSequentiallyAsync(key[(key.IndexOf('.') + 1)..]);
        await Expect(create.AnnotationKeyOptions).ToHaveCountAsync(1);
        await Expect(create.AnnotationKeyOptions).ToHaveTextAsync(key);
        await Expect(create.AnnotationKeyHelp).ToBeVisibleAsync();

        await Step(3, "Pick the option and click \"Create\"");

        // Typed text alone is not sent: the key counts once its option is picked.
        await create.AnnotationKeyOptions.ClickAsync();
        await Expect(create.AnnotationKey).ToHaveValueAsync(key);
        await create.PickCredentialKindAsync(model.CredentialKind);
        var secret = await create.CreateAsync();
        var id = await secret.IdAsync();
        createdMachines.Add((project, id));
        await Step(4, "Tick \"I have stored these credentials\" and click \"Done\"");
        await secret.AcknowledgeAsync();
        await Expect(machines.MachineCell(id, "Annotation")).ToHaveTextAsync(key);

        await Step(5, "Click the machine's id link");
        var detail = await machines.OpenMachineAsync(id);
        await Expect(detail.Value("Annotation")).ToHaveTextAsync(key);
    }

    // ACC-MCH-08: A Reader has no access to Machines.
    // A Reader's Machines page offers no New machine, its list shows No access with Retry, and the Administrator
    // sections are not there.
    [Test]
    [TestCase(163)]
    [NoInputModel("It only opens the Machines page as a Reader and looks at its No access state.")]
    [UserRole(Role.Reader)]
    public async Task Machines_Reader_ShowsNoAccess()
    {
        var machines = new MachinesPage(App, Routes);
        await Step(1, "Open the Machines page");
        await machines.OpenAsync();
        await Expect(machines.NoAccess).ToBeVisibleAsync();
        await Expect(machines.RetryButton).ToBeVisibleAsync();
        await Expect(machines.NewMachineButton).ToHaveCountAsync(0);
        await Step(2, "Look below the list");
        await Expect(machines.SharedCertificates.Root).ToHaveCountAsync(0);
        await Expect(machines.TrustedIssuers.Root).ToHaveCountAsync(0);
    }

    // Deletes the machines the test created and did not delete itself, project by project, then a disposable project.
    protected override async Task CleanUpAsync()
    {
        foreach (var project in createdMachines.GroupBy(machine => machine.Routes))
        {
            var machines = new MachinesPage(App, project.Key);
            await machines.OpenAsync();
            foreach (var (_, id) in project)
            {
                await machines.DeleteMachineIfListedAsync(id);
            }
        }

        await base.CleanUpAsync();
    }

    // Checks exactly the scopes of New machine that are checked; every other scope is not.
    private static async Task ExpectScopesAsync(MachineCreateDialog dialog, params string[] checkedScopes)
    {
        foreach (var scope in AllScopes)
        {
            if (checkedScopes.Contains(scope, StringComparer.Ordinal))
            {
                await Expect(dialog.Scope(scope)).ToBeCheckedAsync();
            }
            else
            {
                await Expect(dialog.Scope(scope)).Not.ToBeCheckedAsync();
            }
        }
    }
}
