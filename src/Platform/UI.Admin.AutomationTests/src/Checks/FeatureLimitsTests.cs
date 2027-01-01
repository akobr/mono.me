using _42.Platform.UI.Admin.Automation.Pages;
using _42.Testing.UI.Automation.Runtime.TUnit;
using Microsoft.Playwright;
using TUnit.Core.Exceptions;
using static Microsoft.Playwright.Assertions;

namespace _42.Platform.UI.Admin.AutomationTests.Checks;

// A test that needs a credential kind or a secret level that the deployment doesn't offer, or that the plan of the
// organization doesn't include, is skipped with the reason and never fails for it (424-458), also where the settings
// leave out what the deployment doesn't offer (424-607): the real page objects against a stand-in of the settings, of New
// machine and of New organization, with the markup of CredentialKindsField.vue, SecretsPolicyCard.vue,
// MachineCreateDialog.vue and OrganizationCreateDialog.vue and the messages of the API, in a headless Chromium
// (StandInPage). The page may know the reason before the test looks, while it clicks, or only once the API refused the
// save.
[Category(PlatformCategories.ChromiumChecks)]
[ParallelLimiter<StandInPageLimit>]
[Unreported]
public sealed class FeatureLimitsTests
{
    private const string NotOffered = "This deployment doesn't offer it.";
    private const string NotInPlan = "The plan of the organization doesn't include it.";
    private const string KindNotOffered = "This deployment doesn't offer federated machines (Federated).";
    private const string LevelNotInPlan = "The plan of the organization 'acme' doesn't include the protection level 'Hsm' (Hsm).";

    private static readonly AppRoutes Routes = new("acme", "billing", AppRoutes.DefaultView);

    [Test]
    [Arguments(NotOffered)]
    [Arguments(NotInPlan)]
    [Arguments("The plan of the organization doesn't include it, but the operator of the platform can add it.")]
    [Arguments("This deployment turned it off, so its machines don't work now. The project keeps it, and they work again once it is offered again.")]
    public async Task ADisabledKind_SkipsTheTest_WithTheReason(string reason)
    {
        await using var browser = await StandInPage.OpenAsync(Settings(Control("checkbox", "Federated", reason)));

        var skip = await SkipOfAsync(() => SettingsOf(browser).EnableCredentialKindAsync("Federated"));

        await Assert.That(skip).IsEqualTo($"The test needs the credential kind Federated. {reason}");
    }

    [Test]
    public async Task ADisabledLevel_SkipsTheTest_WithTheReason()
    {
        await using var browser = await StandInPage.OpenAsync(Settings(level: Control("switch", "Allow HSM", NotInPlan)));

        var skip = await SkipOfAsync(() => LevelsOf(browser).AllowLevelOrSkipAsync("HSM"));

        await Assert.That(skip).IsEqualTo($"The test needs the secret level HSM. {NotInPlan}");
    }

    // Without the control there is no reason to read.
    [Test]
    public async Task ALeftOutKind_SkipsTheTest()
    {
        await using var browser = await StandInPage.OpenAsync(Settings(Control("checkbox", "ApiKey")));

        var skip = await SkipOfAsync(() => SettingsOf(browser).EnableCredentialKindAsync("Federated"));

        await Assert.That(skip).IsEqualTo("The test needs the credential kind Federated. The settings leave it out, so this deployment doesn't offer it.");
    }

    [Test]
    public async Task ALeftOutLevel_SkipsTheTest()
    {
        await using var browser = await StandInPage.OpenAsync(Settings(level: Control("switch", "Allow Standard")));
        var levels = LevelsOf(browser);

        const string expected = "The test needs the secret level HSM. The settings leave it out, so this deployment doesn't offer it.";
        await Assert.That(await SkipOfAsync(() => levels.AllowLevelOrSkipAsync("HSM"))).IsEqualTo(expected);
        await Assert.That(await SkipOfAsync(() => levels.SkipWithoutLevelAsync("Hsm"))).IsEqualTo(expected);
        await levels.SkipWithoutLevelAsync("Standard");
    }

    // A control that the page objects don't know: the label changed, which a skip would hide, also where the deployment
    // leaves out others.
    [Test]
    [Arguments("ApiKey", "Certificate", "CertificateAndApiKey", "ClientCredentials", "Workload identity")]
    [Arguments("ApiKey", "Workload identity")]
    public async Task AKindWithAnotherName_FailsTheTest(params string[] shown)
    {
        await using var browser = await StandInPage.OpenAsync(Settings(string.Concat(shown.Select(kind => Control("checkbox", kind)))));

        await Assert.That(await FailureOfAsync(() => SettingsOf(browser).EnableCredentialKindAsync("Federated"))).IsTypeOf<System.TimeoutException>();
    }

    [Test]
    public async Task ALevelWithAnotherName_FailsTheTest()
    {
        await using var browser = await StandInPage.OpenAsync(Settings(level: Control("switch", "Allow Hardware")));

        await Assert.That(await FailureOfAsync(() => LevelsOf(browser).AllowLevelOrSkipAsync("HSM"))).IsTypeOf<System.TimeoutException>();
    }

    // The card of the recipients goes with HYOK.
    [Test]
    public async Task ARecipientWithoutHyok_SkipsTheTest()
    {
        await using var browser = await StandInPage.OpenAsync(Settings(level: Control("switch", "Allow Standard")));

        var skip = await SkipOfAsync(() => SettingsOf(browser).AddRecipientAsync("Invoicing", "invoicing-api", "a key"));

        await Assert.That(skip).IsEqualTo("The test needs the secret level HYOK. The settings leave it out, so this deployment doesn't offer it.");
    }

    // Before the card has loaded, nothing says that a kind is left out.
    [Test]
    public async Task ACardThatDoesNotLoad_FailsTheTest()
    {
        await using var browser = await StandInPage.OpenAsync(Settings());
        await browser.Page.EvaluateAsync("document.querySelectorAll('button').forEach(button => button.remove())");

        await Assert.That(await FailureOfAsync(() => SettingsOf(browser).EnableCredentialKindAsync("Federated"))).IsTypeOf<PlaywrightException>();
    }

    // What belongs to machines with a certificate: for an Administrator by the kinds, for others by the box.
    [Test]
    [Arguments("ApiKey", false)]
    [Arguments("Certificate", true)]
    [Arguments("CertificateAndApiKey", true)]
    public async Task TheKindsOfAnAdministrator_TellAboutTheCertificates(string kind, bool shown)
    {
        await using var browser = await StandInPage.OpenAsync(Settings(Control("checkbox", kind)));

        await Assert.That(await SettingsOf(browser).ShowsCertificateMachinesAsync()).IsEqualTo(shown);
    }

    [Test]
    [Arguments("Federated machines", false)]
    [Arguments("Machines with a certificate", true)]
    public async Task TheBoxesOfAReader_TellAboutTheCertificates(string box, bool shown)
    {
        var group = $"""<fieldset role="group" aria-label="Only these machines get secrets">{Control("checkbox", box)}</fieldset>""";
        await using var browser = await StandInPage.OpenAsync(Settings("<p>The policy is visible and editable for Administrators.</p>", group));
        await browser.Page.EvaluateAsync("[...document.querySelectorAll('button')].find(button => button.textContent === 'Save machine policy').remove()");

        await Assert.That(await SettingsOf(browser).ShowsCertificateMachinesAsync()).IsEqualTo(shown);
    }

    // The click waits for an enabled control until its timeout, and the reason is there by then.
    [Test]
    public async Task AReasonThatComesDuringTheClick_SkipsTheTest()
    {
        await using var browser = await StandInPage.OpenAsync(Settings(Control("checkbox", "Federated", string.Empty)));
        await browser.Page.EvaluateAsync("reason => setTimeout(() => { document.getElementById('reason').textContent = reason; }, 300)", NotOffered);

        var skip = await SkipOfAsync(() => SettingsOf(browser).EnableCredentialKindAsync("Federated"));

        await Assert.That(skip).IsEqualTo($"The test needs the credential kind Federated. {NotOffered}");
    }

    // A control may be disabled for another reason, such as a role that can't change the policy.
    [Test]
    public async Task ADisabledKind_WithoutSuchAReason_FailsTheTest()
    {
        await using var browser = await StandInPage.OpenAsync(Settings(Control("checkbox", "Federated", string.Empty)));

        await Assert.That(await FailureOfAsync(() => SettingsOf(browser).EnableCredentialKindAsync("Federated"))).IsTypeOf<System.TimeoutException>();
    }

    [Test]
    public async Task ARefusedKind_SkipsTheTest_WithTheMessageOfTheApi()
    {
        await using var browser = await StandInPage.OpenAsync(Settings(Control("checkbox", "Federated"), refusal: KindNotOffered));
        var settings = SettingsOf(browser);
        await settings.EnableCredentialKindAsync("Federated");

        await Assert.That(await SkipOfAsync(settings.SaveMachinePolicyAsync)).IsEqualTo(KindNotOffered);
    }

    [Test]
    [Arguments(LevelNotInPlan)]
    [Arguments("This deployment doesn't offer the protection level 'Hsm' now. The stored values are kept, but none can be read or written.")]
    [Arguments("The protection level 'Hsm' is not configured in this deployment.")]
    public async Task ARefusedLevel_SkipsTheTest_WithTheMessageOfTheApi(string refusal)
    {
        await using var browser = await StandInPage.OpenAsync(Settings(level: Control("switch", "Allow HSM"), refusal: refusal));

        await Assert.That(await SkipOfAsync(() => LevelsOf(browser).AllowLevelOrSkipAsync("HSM"))).IsEqualTo(refusal);
    }

    [Test]
    public async Task AnotherRefusal_FailsTheTest_WithTheMessageOfTheApi()
    {
        const string refusal = "Add at least one enabled recipient before enabling client-side encryption (Hyok).";
        await using var browser = await StandInPage.OpenAsync(Settings(Control("checkbox", "Federated"), Control("switch", "Allow HYOK"), refusal));
        var settings = SettingsOf(browser);
        var levels = LevelsOf(browser);

        await settings.EnableCredentialKindAsync("Federated");
        var kinds = await FailureOfAsync(settings.SaveMachinePolicyAsync);
        await Assert.That(kinds.Message).IsEqualTo($"The machine policy of acme/billing was refused: {refusal}");
        var level = await FailureOfAsync(() => levels.AllowLevelOrSkipAsync("HYOK"));
        await Assert.That(level.Message).IsEqualTo($"The secrets policy of acme/billing was refused: {refusal}");

        // The refusal that a test expects.
        await levels.SaveRefusedAsync();
        await Expect(levels.ErrorText).ToHaveTextAsync(refusal);
    }

    [Test]
    public async Task WhatTheProjectCanHave_IsSaved()
    {
        await using var browser = await StandInPage.OpenAsync(Settings(Control("checkbox", "Federated"), Control("switch", "Allow HSM")));
        var settings = SettingsOf(browser);

        await settings.EnableCredentialKindAsync("Federated");
        await settings.SaveMachinePolicyAsync();
        await LevelsOf(browser).AllowLevelOrSkipAsync("HSM");

        await Expect(settings.CredentialKind("Federated")).ToBeCheckedAsync();
        await Expect(settings.AllowLevel("HSM")).ToBeCheckedAsync();
    }

    [Test]
    public async Task ADisabledOptionOfNewMachine_SkipsTheTest_WithTheReason()
    {
        await using var browser = await StandInPage.OpenAsync(NewMachine(NotOffered));

        var skip = await SkipOfAsync(() => MachineDialogOf(browser).PickCredentialKindAsync("Federated"));

        await Assert.That(skip).IsEqualTo($"The test needs a machine of the credential kind Federated. {NotOffered}");
    }

    // With no kind that a new machine can have, the dialog keeps the default of the project and disables Create.
    [Test]
    [Arguments("ApiKey", NotOffered)]
    [Arguments("Federated", NotInPlan)]
    public async Task APreselectedKind_ThatNoNewMachineCanHave_SkipsTheTest_WithTheReason(string kind, string reason)
    {
        await using var browser = await StandInPage.OpenAsync(NewMachine(selected: kind));
        await LeaveNoKindAsync(browser);

        var skip = await SkipOfAsync(() => MachineDialogOf(browser).PickCredentialKindAsync(kind));

        await Assert.That(skip).IsEqualTo($"The test needs a machine of the credential kind {kind}. {reason}");
    }

    [Test]
    public async Task AReasonThatComesAfterThePick_SkipsTheTest()
    {
        await using var browser = await StandInPage.OpenAsync(NewMachine());
        var dialog = MachineDialogOf(browser);
        await dialog.PickCredentialKindAsync("ApiKey");
        await LeaveNoKindAsync(browser);

        await Assert.That(await SkipOfAsync(dialog.CreateAsync)).IsEqualTo($"The test needs a machine of the credential kind ApiKey. {NotOffered}");
    }

    // Create is also disabled for another reason, such as a machine without a runtime scope.
    [Test]
    public async Task ADisabledCreate_WithoutSuchAReason_FailsTheTest()
    {
        await using var browser = await StandInPage.OpenAsync(NewMachine());
        await browser.Page.EvaluateAsync("document.getElementById('create').disabled = true");

        await Assert.That(await FailureOfAsync(MachineDialogOf(browser).CreateAsync)).IsTypeOf<System.TimeoutException>();
    }

    [Test]
    [Arguments("This deployment doesn't offer machines with an API key (ApiKey).")]
    [Arguments("The plan of the organization 'acme' doesn't include machines with an API key (ApiKeys).")]
    public async Task ARefusedMachine_SkipsTheTest_WithTheMessageOfTheApi(string refusal)
    {
        await using var browser = await StandInPage.OpenAsync(NewMachine(refusal: refusal));
        var dialog = MachineDialogOf(browser);
        await dialog.PickCredentialKindAsync("ApiKey");

        await Assert.That(await SkipOfAsync(dialog.CreateAsync)).IsEqualTo(refusal);
    }

    [Test]
    public async Task AnotherRefusalOfAMachine_FailsTheTest_WithTheMessageOfTheApi()
    {
        const string refusal = "The credential kind ApiKey is not enabled in the project acme.billing.";
        await using var browser = await StandInPage.OpenAsync(NewMachine(refusal: refusal));

        var failure = await FailureOfAsync(MachineDialogOf(browser).CreateAsync);

        await Assert.That(failure.Message).IsEqualTo($"The machine was refused: {refusal}");
    }

    [Test]
    [Arguments(KindNotOffered)]
    [Arguments("Federated machine access is not configured for this deployment.")]
    public async Task ARefusedFederatedMachine_SkipsTheTest_WithTheMessageOfTheApi(string refusal)
    {
        await using var browser = await StandInPage.OpenAsync(NewMachine(refusal: refusal));
        var dialog = MachineDialogOf(browser);
        await dialog.PickCredentialKindAsync("Federated");

        await Assert.That(await SkipOfAsync(dialog.CreateFederatedAsync)).IsEqualTo(refusal);
    }

    // An account has one personal organization, so a test creates a commercial one whatever the dialog preselects.
    [Test]
    [Arguments("Personal")]
    [Arguments("Commercial")]
    public async Task ANewOrganization_IsCommercial(string preselected)
    {
        await using var browser = await StandInPage.OpenAsync(NewOrganization(preselected));

        await new OrganizationsPage(AppOf(browser), Routes).SubmitNewOrganizationAsync("acme-tools", "web-shop", "The tools of acme.");

        await Expect(browser.Page.Locator("#created")).ToHaveTextAsync("Commercial acme-tools web-shop The tools of acme.");
    }

    // The cards "Machine authentication" and "Allowed levels" and the toaster. A save answers with the refusal, as a toast
    // or as the alert of the card, or with its toast.
    private static string Settings(string kind = "", string level = "", string? refusal = null)
    {
        var refused = refusal is null ? "null" : $"`{refusal}`";
        return $$"""
            <!doctype html>
            <html><body>
            <div data-slot="root">
              <h2>Machine authentication</h2>
              {{kind}}
              <button onclick="{{refused}} ? toast('The policy was not saved', {{refused}}) : toast('Machine policy saved')">Save machine policy</button>
            </div>
            <div data-slot="root">
              <h3>Allowed levels</h3>
              <button role="switch" aria-label="Allow Public" aria-checked="true" disabled></button>
              {{level}}
              <div id="alert"></div>
              <button onclick="{{refused}} ? refuse({{refused}}) : toast('Secrets policy saved')">Save secrets policy</button>
            </div>
            <div role="region" aria-label="Notifications (F8)"><ol></ol></div>
            <script>
              function toast(title, description) {
                document.querySelector('ol').innerHTML += `<li data-slot="root"><div data-slot="wrapper"><div data-slot="title">${title}</div>${description ? `<div data-slot="description">${description}</div>` : ''}</div></li>`;
              }
              function refuse(description) {
                document.getElementById('alert').innerHTML = `<div data-slot="root" role="alert"><div data-slot="wrapper"><div data-slot="description">${description}</div></div></div>`;
              }
            </script>
            </body></html>
            """;
    }

    // A checkbox or a switch with its description; with a reason it is disabled, and the reason is below it.
    private static string Control(string role, string name, string? reason = null)
    {
        var limits = reason is null ? string.Empty : "disabled aria-describedby=\"reason\"";
        var note = reason is null ? string.Empty : $"""<p id="reason">{reason}</p>""";
        return $"""
            <div data-slot="root">
              <button role="{role}" aria-label="{name}" aria-checked="false" {limits} onclick="this.setAttribute('aria-checked', this.getAttribute('aria-checked') === 'false')"></button>
              <div data-slot="wrapper"><label data-slot="label">{name}</label><p data-slot="description">What it is.</p></div>
            </div>
            {note}
            """;
    }

    // "New machine access" with the kinds ApiKey and Federated; Create answers with the refusal.
    private static string NewMachine(string? reason = null, string refusal = "", string selected = "ApiKey")
    {
        var limits = reason is null ? string.Empty : "aria-disabled=\"true\"";
        var description = reason is null ? string.Empty : $"""<span data-slot="itemDescription">{reason}</span>""";
        return $"""
            <!doctype html>
            <html><body>
            <div role="dialog" aria-label="New machine access">
              <div data-slot="wrapper"><h2 data-slot="title">New machine access</h2><p data-slot="description">For acme/billing.</p></div>
              <div data-slot="root"><div data-slot="wrapper"><label data-slot="label">Annotation.Read</label><p data-slot="description">Reads annotations.</p></div></div>
              <div id="no-kind"></div>
              <button role="combobox" aria-label="Credential kind" onclick="document.querySelector('[role=listbox]').hidden = false">{selected}</button>
              <div id="alert"></div>
              <button id="create" onclick="document.getElementById('alert').innerHTML = `<div data-slot='root'><div data-slot='wrapper'><div data-slot='description'>{refusal}</div></div></div>`">Create</button>
            </div>
            <div role="listbox" hidden>
              <div role="option" aria-labelledby="api-key"><span id="api-key">ApiKey</span></div>
              <div role="option" aria-labelledby="federated" {limits} onclick="document.querySelector('[role=combobox]').textContent = 'Federated'; this.parentElement.hidden = true"><span id="federated">Federated</span>{description}</div>
            </div>
            </body></html>
            """;
    }

    // The page learns that no new machine can have a kind of the project: New machine says why and disables Create.
    private static Task LeaveNoKindAsync(StandInPage browser)
    {
        return browser.Page.EvaluateAsync(
            """
            reasons => {
              document.getElementById('no-kind').innerHTML = `<div data-slot="root"><div data-slot="wrapper"><div data-slot="title">No new machine can have an enabled credential kind</div><div data-slot="description">${reasons.map(reason => `<p>${reason}</p>`).join('')}</div></div></div>`;
              document.getElementById('create').disabled = true;
            }
            """,
            new[] { $"CertificateAndApiKey: {NotInPlan}", $"ApiKey: {NotOffered}", $"Federated: {NotInPlan}", "Enable another kind in Settings, under Machine authentication." });
    }

    // The dialog "New organization"; "Create organization" closes it and says what it would send.
    private static string NewOrganization(string preselected)
    {
        return $$"""
            <!doctype html>
            <html><body>
            <div role="dialog" aria-label="New organization">
              <input aria-label="Organization*"><input aria-label="First project*"><textarea aria-label="Project description"></textarea>
              <fieldset role="radiogroup" aria-label="Type">
                {{Radio("Personal")}}{{Radio("Commercial")}}
              </fieldset>
              <button onclick="create()">Create organization</button>
            </div>
            <p id="created"></p>
            <script>
              function pick(radio) {
                document.querySelectorAll('[role=radio]').forEach(other => other.setAttribute('aria-checked', other === radio));
              }
              function create() {
                const type = document.querySelector('[role=radio][aria-checked=true]').getAttribute('aria-label');
                const fields = [...document.querySelectorAll('input, textarea')].map(field => field.value);
                document.getElementById('created').textContent = [type, ...fields].join(' ');
                document.querySelector('[role=dialog]').remove();
              }
            </script>
            </body></html>
            """;

        string Radio(string type)
        {
            return $"""<button role="radio" aria-label="{type}" aria-checked="{(type == preselected ? "true" : "false")}" onclick="pick(this)"></button>""";
        }
    }

    private static App AppOf(StandInPage browser)
    {
        browser.Page.SetDefaultTimeout(2_000);
        return new App(browser.Page, apiWriteTimeoutMs: 2_000);
    }

    private static ProjectSettingsPage SettingsOf(StandInPage browser)
    {
        return new ProjectSettingsPage(AppOf(browser), Routes);
    }

    private static AllowedLevelsCard LevelsOf(StandInPage browser)
    {
        return new AllowedLevelsCard(AppOf(browser), Routes);
    }

    private static MachineCreateDialog MachineDialogOf(StandInPage browser)
    {
        return new MachineCreateDialog(AppOf(browser), Routes);
    }

    // The reason of the skip.
    private static async Task<string> SkipOfAsync(Func<Task> action)
    {
        var failure = await FailureOfAsync(action);
        return failure is SkipTestException skip ? skip.Reason : throw new InvalidOperationException("The page object failed instead of skipping the test.", failure);
    }

    private static async Task<Exception> FailureOfAsync(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception exception)
        {
            return exception;
        }

        throw new InvalidOperationException("The page object did not fail.");
    }
}
