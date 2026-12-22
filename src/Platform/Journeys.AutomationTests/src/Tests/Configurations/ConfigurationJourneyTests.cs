using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using _42.Platform.Automation.Shared.Steps;
using _42.Platform.Cli.Automation.Access;
using _42.Platform.Cli.Automation.Steps;
using _42.Platform.UI.Admin.Automation.Pages;
using _42.Platform.UI.Admin.Automation.Steps;
using _42.Testing.UI.Automation;

namespace _42.Platform.Journeys.AutomationTests.Tests.Configurations;

// A configuration across the surfaces: what a person saves in the admin UI is what a pipeline exports with sform and what
// the API returns, for the same machine.
public sealed class ConfigurationJourneyTests : JourneyTest
{
    private const string Greeting = "Grüezi & \"welcome\"";

    // The documents as the editor gets them: the characters themselves, not their escapes.
    private static readonly JsonSerializerOptions EditorJson = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    // Filled in step 2, for the clean-up: the machines page of the project, and the machine's id once the dialog shows it.
    // TUnit makes an instance per attempt, so each list belongs to one attempt.
    private readonly List<MachinesPage> machinesPages = [];
    private readonly List<string> machineIds = [];

    // JRN-CFG-01: A value set in the admin UI is what sform exports and the API returns.
    [Test]
    [TestCase("JRN-CFG-01")]
    [UserRole(Role.Owner)]
    public async Task Configuration_SetInTheAdminUi_IsExportedBySform(CancellationToken cancellationToken)
    {
        var project = await Organization.CreateDisposableProjectAsync(PlatformData.ProjectKey(), cancellationToken);
        var routes = AppRoutes.For(Target) with { Organization = project.Organization, Project = project.Project, View = AppRoutes.DefaultView };
        var export = new ConfigurationExportSteps(Sform);
        var api = new ConfigurationApiSteps(Api);
        var configuration = new ConfigurationDetail(App, routes);
        var first = new JsonObject { ["greeting"] = Greeting, ["timeout"] = 30 };

        await Step(1, "In the admin UI, create a responsibility and save its configuration");
        var key = await ConfigurationSteps.CreateResponsibilityAsync(App, routes, PlatformData);
        await configuration.OpenAsync(key);
        await ConfigurationSteps.StoreVersionsAsync(App, configuration, first.ToJsonString(EditorJson));

        await Step(2, "In the admin UI, create a machine with an API key");
        var machines = new MachinesPage(App, routes);
        machinesPages.Add(machines);
        await machines.OpenAsync();
        var (id, apiKey) = await machines.CreateApiKeyMachineAsync(machineIds.Add);
        Scope.AddSecret(apiKey);
        var machine = MachineCredentials.ForApiKey(apiKey, ApiBaseUrl, project.Key, AppRoutes.DefaultView, id);

        await Step(3, "As the machine, export the configuration with sform");
        await ExpectDocumentAsync("sform's first export", await export.ExportAsync(machine, key, "first.json"), first);

        await Step(4, "Read the resolved configuration from the API with the same key");
        var resolved = await api.ReadResolvedAsync(project.Organization, project.Project, AppRoutes.DefaultView, key, apiKey, cancellationToken);
        await ExpectDocumentAsync("the API", resolved, first);

        await Step(5, "In the admin UI, change the timeout");
        var second = new JsonObject { ["greeting"] = Greeting, ["timeout"] = 45 };
        await configuration.OpenAsync(key);
        await configuration.SetDocumentAsync(second.ToJsonString(EditorJson));
        await configuration.SaveAsync(3);

        await Step(6, "As the machine, export the configuration again");
        await ExpectDocumentAsync("sform's second export", await export.ExportAsync(machine, key, "second.json"), second);
    }

    // Before JourneyTest ends sform: a failure here fails a journey that passed, and keeps the working directory.
    protected override async Task CleanUpJourneyAsync()
    {
        foreach (var machines in machinesPages)
        {
            // The dialog with the key is gone after this line, also when the admin UI does not answer any more.
            await Page.GotoAsync("about:blank");
            await machines.OpenAsync();
            foreach (var id in machineIds)
            {
                // The id comes only once the API created the machine, so a page without its row (no access, an error)
                // means that it was not deleted and that its key stays valid.
                if (await machines.DeleteButton(id).CountAsync() == 0)
                {
                    throw new InvalidOperationException($"The machine {id} is not listed on the machines page of the project, so it was not deleted and its API key stays valid; delete it in the admin UI.");
                }

                await machines.DeleteMachineAsync(id);
            }
        }
    }

    // The whole document, typed: the number 30 is not the text "30", and an extra or a lost key fails too; the order of the
    // keys does not matter, and 30 equals 30.0. The message has both documents.
    private static async Task ExpectDocumentAsync(string where, JsonObject actual, JsonObject expected)
    {
        await Assert.That(JsonNode.DeepEquals(actual, expected))
            .IsTrue()
            .Because($"{where} has {actual.ToJsonString(EditorJson)}, and the admin UI saved {expected.ToJsonString(EditorJson)}");
    }
}
