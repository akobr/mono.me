using System.Text.RegularExpressions;
using _42.Platform.UI.Admin.Automation.Pages;
using _42.Testing.UI.Automation;
using _42.Testing.UI.Automation.Runtime.TUnit;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Access;

// Federation: trusted issuers (the templates, their validation, the JWKS URI and Pasted JWKS key sources, edit and the
// typed delete) and Federated machines (the path from no trusted issuer, the rule editor, the setup dialog, and the
// rules edited on the detail), each in a disposable project: trusted issuers are a project-wide list, and Federated
// needs a change of the machine policy. Where the deployment or the plan of the organization has no Federated machines,
// the test is skipped with the reason. The cleanup deletes the machines a test created, then its trusted issuers.
[Area(Area.Access)]
public sealed partial class FederationTests : PlatformTest
{
    private const string GitHubIssuer = "https://token.actions.githubusercontent.com";

    // The machines and the trusted issuers a test created (in the project of its routes), deleted in CleanUpAsync
    // while listed.
    private readonly List<(AppRoutes Routes, string Id)> createdMachines = [];
    private readonly List<(AppRoutes Routes, string Name)> addedIssuers = [];

    // The model of TrustedIssuers_AddEditDelete_UpdatesList (JsonModels).
    public static IEnumerable<TestDataRow<TrustedIssuerModel>> IssuerChanges()
        => JsonModels.Read<TrustedIssuerModel>(typeof(FederationTests), nameof(TrustedIssuers_AddEditDelete_UpdatesList));

    // The model of TrustedIssuers_TemplatesAndValidation_GuideInput (JsonModels).
    public static IEnumerable<TestDataRow<TrustedIssuerInputModel>> IssuerInputs()
        => JsonModels.Read<TrustedIssuerInputModel>(typeof(FederationTests), nameof(TrustedIssuers_TemplatesAndValidation_GuideInput));

    // The model of Federation_NoIssuerToFederatedMachine_ShowsSetup (JsonModels).
    public static IEnumerable<TestDataRow<FederatedMachineModel>> FederatedMachines()
        => JsonModels.Read<FederatedMachineModel>(typeof(FederationTests), nameof(Federation_NoIssuerToFederatedMachine_ShowsSetup));

    // The model of Federation_EditRules_SavesAndValidates (JsonModels).
    public static IEnumerable<TestDataRow<FederationRulesModel>> RuleChanges()
        => JsonModels.Read<FederationRulesModel>(typeof(FederationTests), nameof(Federation_EditRules_SavesAndValidates));

    // The model of TrustedIssuers_KeySources_RequireJwks (JsonModels).
    public static IEnumerable<TestDataRow<IssuerKeysModel>> KeySources()
        => JsonModels.Read<IssuerKeysModel>(typeof(FederationTests), nameof(TrustedIssuers_KeySources_RequireJwks));

    // ACC-FED-01: Add, edit and delete a trusted issuer from the GitHub template.
    // A new project has no trusted issuer (and Federated disabled); the dialog opens with the GitHub Actions template
    // and needs a value of repository_owner_id; the issuer is listed with its key source, lifetime and claim, its edit
    // keeps the name and the issuer and saves a description, and the typed delete removes it. The issuer and the
    // description come from the JSON model (FederationTests.json).
    [Test]
    [MethodDataSource(nameof(IssuerChanges))]
    [TestCase(204)]
    [UserRole(Role.Owner)]
    [DisposableProject]
    public async Task TrustedIssuers_AddEditDelete_UpdatesList(TrustedIssuerModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        var project = await CreateDisposableProjectAsync();
        Placeholders.Set("name", PlatformData.TrustedIssuerName());
        Placeholders.Set("description", PlatformData.Title());
        var model = Fill(declared);
        var name = model.Issuer.Name;
        var saved = $"Trusted issuer {name} saved";

        await Step(1, "Open the project's Machines");
        var machines = new MachinesPage(App, project);
        await machines.OpenAsync();
        var issuers = machines.TrustedIssuers;
        await issuers.WaitForIssuersAsync();
        await Expect(issuers.FederationDisabled).ToBeVisibleAsync();
        await Expect(issuers.NoTrustedIssuers).ToBeVisibleAsync();

        await Step(2, "Click \"Add trusted issuer\"");
        var add = await issuers.OpenAddDialogAsync();
        await Expect(add.Root).ToHaveAccessibleDescriptionAsync(TrustedIssuerDialog.DescriptionText);
        await Expect(add.Template).ToHaveTextAsync("GitHub Actions");
        await Expect(add.Name).ToHaveValueAsync("github");
        await Expect(add.Issuer).ToHaveValueAsync(GitHubIssuer);
        await Expect(add.ClaimName(1)).ToHaveValueAsync("repository_owner_id");
        await Expect(add.ClaimError("Enter the accepted value of repository_owner_id.")).ToBeVisibleAsync();
        await Expect(add.SubmitButton).ToBeDisabledAsync();

        await Step(3, "Type the name into \"Name\" and 123456 into \"Value 1\"");
        await add.Name.FillAsync(name);
        await add.ClaimValue(1).FillAsync(model.Issuer.RepositoryOwnerId);
        await Expect(add.SubmitButton).ToBeEnabledAsync();
        await Step(4, "Click \"Add issuer\"");
        addedIssuers.Add((project, name));
        await add.SubmitAsync(name);
        await Expect(issuers.NoTrustedIssuers).ToHaveCountAsync(0);
        await Expect(issuers.IssuerCell(name, "Issuer")).ToHaveTextAsync(GitHubIssuer);
        await Expect(issuers.IssuerCell(name, "Key source")).ToHaveTextAsync("Discovery");
        await Expect(issuers.IssuerCell(name, "Max lifetime")).ToHaveTextAsync("1 h (default)");
        await Expect(issuers.IssuerCell(name, "Required claims")).ToHaveTextAsync($"repository_owner_id = {model.Issuer.RepositoryOwnerId}");

        await Step(5, "Click the issuer's \"Edit\"");
        var edit = issuers.EditDialog(name);
        await issuers.EditButton(name).ClickAsync();
        await Expect(edit.Root).ToBeVisibleAsync();
        await Expect(edit.Template).ToHaveCountAsync(0);
        await Expect(edit.Name).ToBeDisabledAsync();
        await Expect(edit.Issuer).Not.ToBeEditableAsync();
        await Expect(edit.IssuerHelp).ToHaveTextAsync("The issuer cannot change: the rules were written for it. Add a new trusted issuer instead.");

        await Step(6, "Type a \"Description\" and click \"Save\"");
        await edit.Description.FillAsync(model.Description);

        // The same toast follows: wait for the first one to close.
        await Expect(App.Toast(saved)).ToBeHiddenAsync();
        await edit.SubmitAsync(name);
        await Expect(issuers.IssuerDescription(name)).ToHaveTextAsync(model.Description);

        await Step(7, "Click the issuer's \"Delete\"");
        var delete = issuers.DeleteDialog(name);
        await issuers.DeleteButton(name).ClickAsync();
        await delete.ExpectOpenAsync();
        await Expect(delete.Root).ToHaveAccessibleDescriptionAsync("Rules that use it stop matching new exchanges within a minute; Storyteller tokens already issued stay valid until they expire. Its name can't be used again while rules of machines still name it.");
        await Expect(delete.Button("Delete")).ToBeDisabledAsync();

        await Step(8, "Type the name to confirm and click \"Delete\"");
        await Expect(delete.Root.GetByRole(AriaRole.Textbox, new() { Name = $"Type {name} to confirm", Exact = true })).ToBeVisibleAsync();
        await delete.TypeConfirmationAsync(name);
        await delete.ConfirmAsync("Delete");
        await Expect(App.Toast($"Trusted issuer {name} deleted")).ToBeVisibleAsync();
        addedIssuers.Remove((project, name));
        await Expect(issuers.IssuerRow(name)).ToHaveCountAsync(0);
        await Expect(issuers.NoTrustedIssuers).ToBeVisibleAsync();
    }

    // ACC-FED-02: Issuer templates fill the dialog, and invalid or taken names and an http issuer are refused.
    // Vercel, Azure managed identity and Kubernetes fill the name, the issuer (with its placeholder to replace), the
    // lifetime and the claims; an invalid and a taken name are refused in the field; the API refuses an http issuer in
    // the dialog, and Cancel adds nothing. The issuers and the typed names come from the JSON model (FederationTests.json).
    [Test]
    [MethodDataSource(nameof(IssuerInputs))]
    [TestCase(206)]
    [UserRole(Role.Owner)]
    [DisposableProject]
    public async Task TrustedIssuers_TemplatesAndValidation_GuideInput(TrustedIssuerInputModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        var project = await CreateDisposableProjectAsync();
        Placeholders.Set("x", PlatformData.TrustedIssuerName());
        Placeholders.Set("new", PlatformData.TrustedIssuerName());
        var model = Fill(declared);
        var (taken, refused) = (model.Existing.Name, model.NewName);

        var machines = new MachinesPage(App, project);
        await machines.OpenAsync();
        var issuers = machines.TrustedIssuers;
        addedIssuers.Add((project, taken));
        await issuers.AddGitHubIssuerAsync(taken, model.Existing.RepositoryOwnerId);

        await Step(1, "Click \"Add trusted issuer\" and pick \"Vercel\" in \"Template\"");
        var dialog = await issuers.OpenAddDialogAsync();
        await dialog.PickTemplateAsync("Vercel");
        await Expect(dialog.Name).ToHaveValueAsync("vercel");
        await Expect(dialog.Issuer).ToHaveValueAsync("https://oidc.vercel.com/<team-slug>");
        await Expect(dialog.IssuerError).ToHaveTextAsync("Replace <team-slug> with the value of your platform.");
        await Expect(dialog.MaxTokenLifetime).ToHaveValueAsync(Lifetime7200());
        await Expect(dialog.ClaimName(1)).ToHaveValueAsync("owner_id");

        await Step(2, "Pick \"Azure managed identity\"");
        await dialog.PickTemplateAsync("Azure managed identity");
        await Expect(dialog.Name).ToHaveValueAsync("azure");
        await Expect(dialog.Issuer).ToHaveValueAsync("https://login.microsoftonline.com/<tenant-id>/v2.0");
        await Expect(dialog.IssuerError).ToHaveTextAsync("Replace <tenant-id> with the value of your platform.");
        await Expect(dialog.MaxTokenLifetime).ToHaveValueAsync(Lifetime86700());
        await Expect(dialog.ClaimName(1)).ToHaveCountAsync(0);
        await Expect(dialog.SubmitButton).ToBeDisabledAsync();

        await Step(3, "Pick \"Kubernetes\"");
        await dialog.PickTemplateAsync("Kubernetes");
        await Expect(dialog.Name).ToHaveValueAsync("kubernetes");
        await Expect(dialog.Issuer).ToBeEmptyAsync();
        await Expect(dialog.Issuer).ToHaveAttributeAsync("placeholder", "https://westeurope.oic.prod-aks.azure.com/<tenant>/<id>/");
        await Expect(dialog.MaxTokenLifetime).ToBeEmptyAsync();
        await Expect(dialog.TemplateHelp("Kubernetes")).ToContainTextAsync("oidcIssuerProfile.issuerUrl");

        await Step(4, "Type \"Not valid\" into \"Name\"");
        await dialog.Name.FillAsync(model.InvalidName);
        await Expect(dialog.NameError).ToHaveTextAsync("Use 1 to 63 lower-case letters, digits or hyphens, starting and ending with a letter or a digit.");

        await Step(5, "Type the existing issuer's name into \"Name\"");
        await dialog.Name.FillAsync(taken);
        await Expect(dialog.NameError).ToHaveTextAsync($"The trusted issuer {taken} exists already; edit it in the list.");

        await Step(6, "Pick \"Custom\", type a new name and an http issuer, and click \"Add issuer\"");

        // Custom keeps the typed name, so the new name follows it.
        await dialog.PickTemplateAsync("Custom");
        await dialog.Name.FillAsync(refused);
        await dialog.Issuer.FillAsync(model.HttpIssuer);

        // A deployment that allows private networks (development only) would store it; the cleanup deletes it then.
        addedIssuers.Add((project, refused));
        await dialog.SubmitButton.ClickAsync();
        await Expect(dialog.Failure($"The issuer {model.HttpIssuer} cannot be discovered: it must use https.")).ToBeVisibleAsync();
        await Expect(dialog.Root).ToBeVisibleAsync();

        await Step(7, "Click \"Cancel\"");
        await dialog.CancelButton.ClickAsync();
        await Expect(dialog.Root).ToBeHiddenAsync();
        await Expect(issuers.IssuerRows).ToHaveCountAsync(1);
        await Expect(issuers.IssuerRow(taken)).ToBeVisibleAsync();
        await Expect(issuers.IssuerRow(refused)).ToHaveCountAsync(0);
        addedIssuers.Remove((project, refused));
    }

    // ACC-FED-03: From no trusted issuer to a Federated machine with its setup.
    // With Federated enabled and no trusted issuer, New machine's Federated kind sends an Administrator to the Trusted
    // issuers section; with a GitHub issuer added there, Rule 1 preselects it with the project's token endpoint, and the
    // created machine shows its setup (no secret) and lists as Federated without Reset. The credential kind, the issuer and
    // the subject come from the JSON model (FederationTests.json).
    [Test]
    [MethodDataSource(nameof(FederatedMachines))]
    [TestCase(209)]
    [UserRole(Role.Owner)]
    [DisposableProject]
    public async Task Federation_NoIssuerToFederatedMachine_ShowsSetup(FederatedMachineModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        var project = await CreateDisposableProjectAsync();
        Placeholders.Set("name", PlatformData.TrustedIssuerName());
        Placeholders.Set("repository", PlatformData.Slug());
        var model = Fill(declared);
        var name = model.Issuer.Name;

        await Step(1, "Enable \"Federated\" in the project's Settings and click \"Save machine policy\"");
        await new ProjectSettingsPage(App, project).SaveMachinePolicyWithKindAsync(model.CredentialKind);

        await Step(2, "Open Machines, click \"New machine\" and pick \"Federated\"");
        var machines = new MachinesPage(App, project);
        await machines.OpenAsync();
        var create = await machines.OpenCreateDialogAsync();
        await create.PickCredentialKindAsync(model.CredentialKind);
        await Expect(create.NoTrustedIssuers).ToBeVisibleAsync();
        await Expect(create.NoTrustedIssuersHint).ToHaveTextAsync("A Federated machine exchanges tokens of a trusted issuer of the project. Add one first, for example for GitHub Actions or Kubernetes.");
        await Expect(create.CreateButton).ToBeDisabledAsync();

        await Step(3, "Activate the link \"Add a trusted issuer\"");
        await create.AddTrustedIssuerLink.PressAsync("Enter");
        await Expect(create.Root).ToBeHiddenAsync();
        await App.ExpectAtAsync(project.Machines);
        await Expect(Page).ToHaveURLAsync(TrustedIssuersHash());
        var issuers = machines.TrustedIssuers;

        // The section takes the focus once the dialog's leave transition ended.
        await Expect(issuers.Root).ToBeFocusedAsync();
        await Expect(issuers.Root).ToBeInViewportAsync();
        await Expect(issuers.NoTrustedIssuers).ToBeVisibleAsync();

        await Step(4, "Add a GitHub trusted issuer");
        addedIssuers.Add((project, name));
        await issuers.AddGitHubIssuerAsync(name, model.Issuer.RepositoryOwnerId);

        await Step(5, "Click \"New machine\" and pick \"Federated\"");
        await machines.OpenCreateDialogAsync();
        await create.PickCredentialKindAsync(model.CredentialKind);
        var rule = create.Rule(1);
        await Expect(rule.Root).ToBeVisibleAsync();
        await Expect(rule.TrustedIssuer).ToHaveTextAsync(name);
        await Expect(rule.Audience).ToHaveValueAsync(TokenEndpoint(project));
        await Expect(rule.TrustedIssuerHelp).ToHaveTextAsync($"Every token of this issuer must also carry repository_owner_id = {model.Issuer.RepositoryOwnerId}.");
        await Expect(create.CreateButton).ToBeDisabledAsync();

        await Step(6, "Type the subject into \"Subject\" and click \"Create\"");
        await rule.Subject.FillAsync(model.Subject);
        var setup = await create.CreateFederatedAsync();
        var id = await setup.MachineIdAsync();
        createdMachines.Add((project, id));
        await Expect(setup.Root).ToHaveAccessibleDescriptionAsync(FederatedSetupDialog.DescriptionText);
        await Expect(setup.Snippet("Token exchange (curl)")).ToContainTextAsync($"-d client_id={id}");
        await Expect(setup.Snippet("GitHub Actions step")).ToContainTextAsync("id-token: write");
        await Expect(Page.GetByText("Shown only once", new() { Exact = true })).ToHaveCountAsync(0);

        await Step(7, "Click \"Done\"");
        await setup.DoneAsync();
        await Expect(machines.MachineCell(id, "Credentials")).ToHaveTextAsync("Federated");
        await Expect(machines.DeleteButton(id)).ToBeVisibleAsync();
        await Expect(machines.ResetButton(id)).ToHaveCountAsync(0);
    }

    // ACC-FED-04: Federation rules are set up and edited on the machine detail.
    // A Federated machine's detail lists its rule with Setup and Edit rules; Setup shows the accepted token and closes
    // with Escape; Edit rules saves a changed subject; a second rule with another service's audience is refused in the
    // dialog, and Cancel keeps the saved rule alone. The issuer and the rules come from the JSON model (FederationTests.json).
    [Test]
    [MethodDataSource(nameof(RuleChanges))]
    [TestCase(216)]
    [UserRole(Role.Owner)]
    [DisposableProject]
    public async Task Federation_EditRules_SavesAndValidates(FederationRulesModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        var project = await CreateDisposableProjectAsync();
        Placeholders.Set("name", PlatformData.TrustedIssuerName());
        Placeholders.Set("repository", PlatformData.Slug());
        Placeholders.Set("second-repository", PlatformData.Slug());
        var model = Fill(declared);
        var (name, subject, staging) = (model.Issuer.Name, model.Subject, model.ChangedSubject);

        await new ProjectSettingsPage(App, project).SaveMachinePolicyWithKindAsync("Federated");

        var machines = new MachinesPage(App, project);
        await machines.OpenAsync();
        addedIssuers.Add((project, name));
        await machines.TrustedIssuers.AddGitHubIssuerAsync(name, model.Issuer.RepositoryOwnerId);
        var id = await machines.CreateDialog.CreateFederatedMachineAsync(machines, name, subject, created => createdMachines.Add((project, created)));

        await Step(1, "Click the machine's id link");
        var detail = await machines.OpenMachineAsync(id);
        await Expect(detail.FederationRules).ToBeVisibleAsync();
        await Expect(detail.RuleItems).ToHaveCountAsync(1);
        await Expect(detail.RuleItem(1)).ToBeVisibleAsync();
        await Expect(detail.RuleIssuer(1)).ToHaveTextAsync(name);
        await Expect(detail.RuleValue(1, "Subject")).ToHaveTextAsync(subject);
        await Expect(detail.SetupButton).ToBeVisibleAsync();
        await Expect(detail.EditRulesButton).ToBeVisibleAsync();

        await Step(2, "Click \"Setup\"");

        // The audience is the dd's own text; a flag of another audience would follow it.
        var audience = await detail.RuleValue(1, "Audience").EvaluateAsync<string>("dd => dd.firstChild.textContent.trim()");
        await detail.SetupButton.ClickAsync();
        var setup = detail.SetupDialog;
        await Expect(setup.Root).ToBeVisibleAsync();
        await Expect(setup.MachineId).ToHaveTextAsync(id);
        await Expect(setup.TokenEndpoint).ToBeVisibleAsync();
        await Expect(setup.AcceptedTokens).ToHaveTextAsync([AcceptedToken(1, name, audience, subject)]);
        await Step(3, "Press Escape");
        await Page.Keyboard.PressAsync("Escape");
        await Expect(setup.Root).ToBeHiddenAsync();
        await Expect(detail.Root).ToBeVisibleAsync();

        await Step(4, "Click \"Edit rules\"");
        var rules = detail.RulesDialog;
        await detail.EditRulesButton.ClickAsync();
        await rules.WaitForOpenAsync();
        await Expect(rules.Root).ToHaveAccessibleDescriptionAsync(rules.DescriptionText);
        await Step(5, "Change the subject of Rule 1 and click \"Save rules\"");
        await rules.Rule(1).Subject.FillAsync(staging);
        await rules.SaveAsync();
        await Expect(detail.RuleValue(1, "Subject")).ToHaveTextAsync(staging);

        await Step(6, "Click \"Edit rules\", then \"Add rule\"");
        await detail.EditRulesButton.ClickAsync();
        await rules.WaitForOpenAsync();
        await rules.AddRuleButton.ClickAsync();
        var second = rules.Rule(2);
        await Expect(second.Root).ToBeVisibleAsync();
        await Expect(second.Audience).ToHaveValueAsync(audience);
        await Expect(second.TrustedIssuer).ToHaveTextAsync(name);
        await Expect(second.RemoveButton).ToBeVisibleAsync();

        await Step(7, "Set the audience of Rule 2 to \"sts.amazonaws.com\", type a subject and click \"Save rules\"");
        await second.Audience.FillAsync(model.RefusedRule.Audience);
        await second.Subject.FillAsync(model.RefusedRule.Subject);
        await rules.SaveRulesButton.ClickAsync();
        await Expect(rules.Failure($"Rule 2: the audience {model.RefusedRule.Audience} belongs to another service.")).ToBeVisibleAsync();
        await Expect(rules.Root).ToBeVisibleAsync();

        await Step(8, "Click \"Cancel\"");
        await rules.CancelAsync();
        await Expect(detail.RuleItems).ToHaveCountAsync(1);
        await Expect(detail.RuleItem(2)).ToHaveCountAsync(0);
        await Expect(detail.RuleValue(1, "Subject")).ToHaveTextAsync(staging);
    }

    // ACC-FED-05: The JWKS URI and Pasted JWKS key sources need their keys, and the Key source column shows them.
    // A Custom issuer starts with Discovery; JWKS URI asks for its URI (the API refuses http), Pasted JWKS for the key
    // set, which saves the issuer with "Pasted JWKS"; its edit shows the pasted set and switches it to a JWKS URI. The
    // issuer, the two URIs and the size of the pasted key come from the JSON model (FederationTests.json).
    [Test]
    [MethodDataSource(nameof(KeySources))]
    [TestCase(217)]
    [UserRole(Role.Owner)]
    [DisposableProject]
    public async Task TrustedIssuers_KeySources_RequireJwks(IssuerKeysModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        var project = await CreateDisposableProjectAsync();
        Placeholders.Set("name", PlatformData.TrustedIssuerName());
        var model = Fill(declared);
        var (name, jwks) = (model.Name, PlatformData.PublicRsaJwks(model.KeyBits));
        var saved = $"Trusted issuer {name} saved";

        await Step(1, "Open the project's Machines and click \"Add trusted issuer\"");
        var machines = new MachinesPage(App, project);
        await machines.OpenAsync();
        var issuers = machines.TrustedIssuers;
        var dialog = await issuers.OpenAddDialogAsync();
        await Expect(dialog.KeySource).ToHaveTextAsync("Discovery");
        await Expect(dialog.KeySourceHelp).ToHaveTextAsync("The issuer’s discovery document (/.well-known/openid-configuration) names its keys.");

        await Step(2, "Pick \"Custom\" in \"Template\", type the name and the issuer");

        // The name of the GitHub template follows the template, so Custom empties it.
        await dialog.PickTemplateAsync("Custom");
        await Expect(dialog.Name).ToBeEmptyAsync();
        await dialog.Name.FillAsync(name);
        await dialog.Issuer.FillAsync(model.Issuer);
        await Expect(dialog.TemplateHelp("Custom")).ToHaveTextAsync("Any OIDC issuer: the exact iss of its tokens (case and a trailing / matter), and its keys from the discovery document, a JWKS URI or a pasted JWKS.");
        await Expect(dialog.SubmitButton).ToBeEnabledAsync();

        await Step(3, "Pick \"JWKS URI\" in \"Key source\"");
        await dialog.PickKeySourceAsync("JWKS URI");
        await Expect(dialog.KeySourceHelp).ToHaveTextAsync("The keys are public at a JWKS URI, the discovery document is not (a cluster with --service-account-jwks-uri).");
        await Expect(dialog.JwksUri).ToHaveAttributeAsync("placeholder", "https://keys.example.com/openid/v1/jwks");
        await Expect(dialog.SubmitButton).ToBeDisabledAsync();

        await Step(4, "Type an http JWKS URI and click \"Add issuer\"");
        await dialog.JwksUri.FillAsync(model.HttpJwksUri);
        addedIssuers.Add((project, name));
        await dialog.SubmitButton.ClickAsync();
        await Expect(dialog.Failure($"The JWKS URI {model.HttpJwksUri} is not valid: it must use https.")).ToBeVisibleAsync();
        await Expect(dialog.Root).ToBeVisibleAsync();

        await Step(5, "Pick \"Pasted JWKS\" in \"Key source\"");
        await dialog.PickKeySourceAsync("Pasted JWKS");
        await Expect(dialog.KeySourceHelp).ToHaveTextAsync("The keys are pasted here and never fetched (a self-managed cluster). Paste them again after a key rotation.");
        await Expect(dialog.JwksUri).ToHaveCountAsync(0);
        await Expect(dialog.Jwks).ToBeVisibleAsync();
        await Expect(dialog.JwksHelp).ToHaveTextAsync("The JSON Web Key Set with 1 to 10 public RSA or EC keys, each with a kid; for example the output of kubectl get --raw /openid/v1/jwks.");
        await Expect(dialog.SubmitButton).ToBeDisabledAsync();

        await Step(6, "Paste the JWKS and click \"Add issuer\"");
        await dialog.Jwks.FillAsync(jwks);
        await dialog.SubmitAsync(name);
        await Expect(issuers.IssuerCell(name, "Issuer")).ToHaveTextAsync(model.Issuer);
        await Expect(issuers.IssuerCell(name, "Key source")).ToHaveTextAsync("Pasted JWKS");
        await Expect(issuers.IssuerCell(name, "Max lifetime")).ToHaveTextAsync("1 h (default)");
        await Expect(issuers.IssuerCell(name, "Required claims")).ToHaveTextAsync("–");

        await Step(7, "Click the issuer's \"Edit\"");
        var edit = issuers.EditDialog(name);
        await issuers.EditButton(name).ClickAsync();
        await Expect(edit.Root).ToBeVisibleAsync();
        await Expect(edit.KeySource).ToHaveTextAsync("Pasted JWKS");
        await Expect(edit.Jwks).ToHaveValueAsync(jwks);

        await Step(8, "Pick \"JWKS URI\", type the JWKS URI and click \"Save\"");
        await edit.PickKeySourceAsync("JWKS URI");
        await Expect(edit.JwksUri).ToBeEmptyAsync();
        await Expect(edit.SubmitButton).ToBeDisabledAsync();
        await edit.JwksUri.FillAsync(model.JwksUri);

        // The same toast follows: wait for the first one to close.
        await Expect(App.Toast(saved)).ToBeHiddenAsync();
        await edit.SubmitAsync(name);
        await Expect(issuers.IssuerCell(name, "Key source")).ToHaveTextAsync("JWKS URI");
    }

    // Deletes the machines the test created, then its trusted issuers (rules may name them), project by project, then the
    // disposable project.
    protected override async Task CleanUpAsync()
    {
        foreach (var project in createdMachines.Select(machine => machine.Routes).Concat(addedIssuers.Select(issuer => issuer.Routes)).Distinct())
        {
            var machines = new MachinesPage(App, project);
            await machines.OpenAsync();
            foreach (var (_, id) in createdMachines.Where(machine => machine.Routes == project))
            {
                await machines.DeleteMachineIfListedAsync(id);
            }

            foreach (var (_, name) in addedIssuers.Where(issuer => issuer.Routes == project))
            {
                await machines.TrustedIssuers.DeleteIssuerIfListedAsync(name);
            }
        }

        await base.CleanUpAsync();
    }

    // The project's token endpoint, which New machine presets as the audience: <API base>/v1/<org>/<project>/access/token.
    private static Regex TokenEndpoint(AppRoutes project)
    {
        return new Regex($@"\/v1\/{Regex.Escape(project.Organization)}\/{Regex.Escape(project.Project)}\/access\/token$");
    }

    // An item of the setup's "Accepted tokens": "Rule <n>: <issuer>, audience <audience>, subject <subject>". A deployed
    // target behind a proxy may name its token endpoint differently from the address the UI calls the API at; the
    // item then flags the audience, which depends on the deployment, not on the rule.
    private static Regex AcceptedToken(int number, string issuer, string audience, string subject)
    {
        static string Escape(string text) => Regex.Escape(text).Replace("/", @"\/", StringComparison.Ordinal);

        return new Regex(
            $@"^\s*Rule {number}:\s*{Escape(issuer)}, audience {Escape(audience)}, subject {Escape(subject)}" +
            @"(\s*\(not the token endpoint: request the platform token with exactly this audience\))?\s*$");
    }

    [GeneratedRegex("#trusted-issuers$")]
    private static partial Regex TrustedIssuersHash();

    // The lifetime with or without the grouping comma of the browser's locale.
    [GeneratedRegex("^7,?200$")]
    private static partial Regex Lifetime7200();

    [GeneratedRegex("^86,?700$")]
    private static partial Regex Lifetime86700();
}
