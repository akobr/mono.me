using _42.Platform.UI.Admin.Automation.Data;
using _42.Platform.UI.Admin.Automation.Pages;
using _42.Platform.UI.Admin.Automation.Steps;
using _42.Testing.UI.Automation;
using _42.Testing.UI.Automation.Runtime.TUnit;
using static Microsoft.Playwright.Assertions;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Configurations;

// Roles: the role gates of the configurations at their boundaries. A Contributor creates and edits, but the Resolved
// tab leaves secret values out; a Reader gets no create action and sees a configuration read-only. Each test acts in
// the project that Target:RoleProjects maps its role to (on the mock acme/shipping for the Contributor and
// northwind/portal for the Reader, where Ada Lovelace holds exactly that role), so every page object uses Routes.
[Area(Area.Configurations)]
public sealed class ConfigurationRoleTests : PlatformTest
{
    // The model of Configurations_Contributor_EditsWithoutSecrets (JsonModels).
    public static IEnumerable<TestDataRow<ConfigurationModel>> ContributorDocuments()
        => JsonModels.Read<ConfigurationModel>(typeof(ConfigurationRoleTests), nameof(Configurations_Contributor_EditsWithoutSecrets));

    // The model of Configurations_Reader_HasNoCreateActions (JsonModels).
    public static IEnumerable<TestDataRow<MissingAnnotationModel>> MissingAnnotations()
        => JsonModels.Read<MissingAnnotationModel>(typeof(ConfigurationRoleTests), nameof(Configurations_Reader_HasNoCreateActions));

    // CFG-ROL-01: A Contributor creates and saves a configuration, and Resolved leaves secret values out.
    // A Contributor gets Create empty and Start from template, then Delete own and no "Read-only"; a document saves as
    // v2. Resolved tells the Contributor that secret values are left out (ContributorWithSecrets sees them), and Reveal
    // shows every value of the document, which comes from the JSON model (ConfigurationRoleTests.json).
    [Test]
    [MethodDataSource(nameof(ContributorDocuments))]
    [TestCase(231)]
    [UserRole(Role.Contributor)]
    public async Task Configurations_Contributor_EditsWithoutSecrets(ConfigurationModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("key", PlatformData.AnnotationKey(PlatformData.Responsibility));
        Placeholders.Set("probe", PlatformData.Slug());
        var model = Fill(declared);
        await ConfigurationSteps.BulkCreateAsync(App, Routes, model.Annotation);

        var configuration = new ConfigurationDetail(App, Routes);
        await Step(1, "Open the key's configuration");
        await configuration.OpenAsync(model.Annotation);
        await Expect(configuration.NoConfigurationHeading).ToBeVisibleAsync();
        await Expect(configuration.CreateEmptyButton).ToBeVisibleAsync();
        await Expect(configuration.StartFromTemplateButton).ToBeVisibleAsync();

        await Step(2, "Click \"Create empty\"");
        await configuration.CreateEmptyAsync();
        await Expect(App.Toast("Configuration created")).ToBeVisibleAsync();
        await Expect(configuration.DeleteOwnButton).ToBeVisibleAsync();
        await Expect(configuration.ReadOnlyBadge).ToHaveCountAsync(0);

        await Step(3, "Replace the text with a document and press Ctrl/Cmd+S");
        await configuration.SetDocumentAsync(ConfigurationText.Indented(model.Document));
        await configuration.SaveAsync(2);

        await Step(4, "Click the tab \"Resolved\"");
        await configuration.OpenTabAsync("Resolved");
        var resolved = configuration.ResolvedView;
        await resolved.WaitForResolvedAsync();
        await Expect(resolved.SecretsAlertTitle).ToBeVisibleAsync();
        await Expect(resolved.SecretsAlertDescription).ToHaveTextAsync(ConfigurationResolved.SecretsLeftOutText);

        await Step(5, "Click \"Reveal\"");
        var revealed = await resolved.RevealAsync();
        foreach (var (name, _) in model.Document)
        {
            await Expect(revealed.Content).ToContainTextAsync(ConfigurationText.Member(model.Document, name));
        }
    }

    // CFG-ROL-02: A Reader gets no New and no create actions.
    // The Reader's list has the filter but no "New configuration". A Reader cannot create anything, so the detail opens
    // a key that does not exist: the empty state explains the inheritance without Create empty or Start from template,
    // Effective says nothing is configured or inherited, and Versions has no history. The key comes from the JSON model
    // (ConfigurationRoleTests.json).
    [Test]
    [MethodDataSource(nameof(MissingAnnotations))]
    [TestCase(232)]
    [UserRole(Role.Reader)]
    public async Task Configurations_Reader_HasNoCreateActions(MissingAnnotationModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("key", PlatformData.AnnotationKey(PlatformData.Responsibility));
        var model = Fill(declared);

        var list = new ConfigurationsPage(App, Routes);
        await Step(1, "Open Configurations");
        await list.OpenAsync();
        await Expect(list.FirstItem.Or(list.EmptyStateHeading)).ToBeVisibleAsync();
        await Expect(list.Filter).ToBeVisibleAsync();
        await Expect(list.NewConfigurationButtons).ToHaveCountAsync(0);

        await Step(2, "Open the configuration of a new key");
        var configuration = new ConfigurationDetail(App, Routes);
        await configuration.OpenAsync(model.Annotation);
        await Expect(configuration.NoConfigurationHeading).ToBeVisibleAsync();
        await Expect(configuration.NoConfigurationDescription).ToBeVisibleAsync();
        await Expect(configuration.CreateEmptyButton).ToHaveCountAsync(0);
        await Expect(configuration.StartFromTemplateButton).ToHaveCountAsync(0);

        await Step(3, "Click the tab \"Effective\"");
        await configuration.OpenTabAsync("Effective");
        var effective = configuration.EffectiveView;
        await Expect(effective.NoConfigurationHeading).ToBeVisibleAsync();
        await Expect(effective.NothingInherited).ToBeVisibleAsync();

        await Step(4, "Click the tab \"Versions\"");
        await configuration.OpenTabAsync("Versions");
        await Expect(configuration.NoHistoryHeading).ToBeVisibleAsync();
    }

    // CFG-ROL-03: A Reader sees an existing configuration read-only.
    // The first configuration of the Reader's seeded list opens with the badge "Read-only" and without Delete own,
    // Revert and Save; its JSON editor cannot be edited, and Resolved leaves secret values out. Mock only: a Reader
    // cannot create a configuration, and a deployed Reader project's content is unknown.
    [Test]
    [TestCase(233)]
    [NoInputModel("It only opens the first configuration of the Reader's list and looks at it read-only.")]
    [UserRole(Role.Reader)]
    [MockOnly("a Reader cannot create a configuration, so the test opens one of the seed of northwind/portal")]
    public async Task Configurations_Reader_SeesConfigurationReadOnly()
    {
        var list = new ConfigurationsPage(App, Routes);
        await Step(1, "Open Configurations and the first configuration");
        await list.OpenAsync();
        await list.OpenItemAsync(list.FirstItem);

        var configuration = new ConfigurationDetail(App, Routes);
        await Expect(configuration.ReadOnlyBadge).ToBeVisibleAsync();
        await Expect(configuration.DeleteOwnButton).ToHaveCountAsync(0);
        await Expect(configuration.RevertButton).ToHaveCountAsync(0);
        await Expect(configuration.SaveButton).ToHaveCountAsync(0);

        await Step(2, "Click \"JSON\"");

        // A schema may apply, so the configuration can open in Form mode.
        await configuration.JsonMode.ClickAsync();
        await Expect(configuration.Editor).ToBeVisibleAsync();
        await Expect(configuration.Editor).Not.ToBeEditableAsync();

        await Step(3, "Click the tab \"Resolved\"");
        await configuration.OpenTabAsync("Resolved");
        var resolved = configuration.ResolvedView;
        await Expect(resolved.SecretsAlertTitle).ToBeVisibleAsync();
        await Expect(resolved.SecretsAlertDescription).ToHaveTextAsync(ConfigurationResolved.SecretsLeftOutText);
    }
}
