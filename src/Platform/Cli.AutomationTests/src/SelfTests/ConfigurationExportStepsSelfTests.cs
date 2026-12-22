using System.Text.Json.Nodes;
using _42.Platform.Cli.Automation.Access;
using _42.Platform.Cli.Automation.Running;
using _42.Platform.Cli.Automation.Steps;
using _42.Testing.UI.Automation.Runtime.Models;

namespace _42.Platform.Cli.AutomationTests.SelfTests;

// The export of a journey (ConfigurationExportSteps) with the built sform against a stub of the API, in a real session
// and scope (SelfTestScope): the command it runs, the machine's variables in sform's requests (its key, its project and
// its view), the document of the file it returns, and its failures: another exit code with the run's output, and a file
// that is no JSON object with the file's name.
[Category(CliCategories.SelfTest)]
public sealed class ConfigurationExportStepsSelfTests
{
    private const string Key = "rst.selftest-export";

    // The resolved and the effective read of the configuration: one version, no binding.
    private const string Configuration = """
        { "AnnotationKey": "rst.selftest-export", "Version": 2, "Hash": "h2", "Content": { "greeting": "Grüezi & \"welcome\"", "timeout": 30 } }
        """;

    [Test]
    public async Task Export_RunsTheCommandAsTheMachine_AndReturnsTheDocument()
    {
        await using var api = new StubApi(request => request.Path.StartsWith("/api/v1/selftest/editor/staging/configuration/" + Key, StringComparison.Ordinal)
            ? StubResponse.Json(Configuration)
            : StubResponse.NotFound);
        await using var run = await SelfTestScope.StartAsync(api.Url, nameof(Export_RunsTheCommandAsTheMachine_AndReturnsTheDocument));
        var sform = new SformSession(run.Scope, api.Url, "ConfigurationExportStepsSelfTests.Export", CancellationToken.None);
        var machine = SelfTestScope.MachineOf(api.Url, "staging");

        var document = await new ConfigurationExportSteps(sform).ExportAsync(machine, Key, "first.json");
        await sform.CleanUpAsync(passed: true);
        var observations = OutputModelFile.Read(await run.EndAsync()).Steps.Single().Observations;

        var expected = JsonNode.Parse("""{ "greeting": "Grüezi & \"welcome\"", "timeout": 30 }""");
        await Assert.That(JsonNode.DeepEquals(document, expected)).IsTrue().Because(document.ToJsonString());
        await Assert.That(observations.Select(observation => observation.Key))
            .IsEquivalentTo(new[] { $"sform story config export {Key} --export first.json --format json" });
        var paths = api.Requests.Select(request => $"{request.Method} {request.Path}").ToList();
        await Assert.That(paths).Contains($"GET /api/v1/selftest/editor/staging/configuration/{Key}/resolved").Because(api.Describe());
        await Assert.That(paths).Contains($"GET /api/v1/selftest/editor/staging/configuration/{Key}").Because(api.Describe());
        await Assert.That(api.Requests.All(request => request.Headers["Authorization"] == $"ApiKey {machine.Variables[MachineCredentials.ApiKeyVariable]}")).IsTrue();
    }

    [Test]
    public async Task AnExport_ThatEndsWithAnotherCode_FailsWithItsOutput()
    {
        await using var api = new StubApi(_ => StubResponse.NotFound);
        await using var run = await SelfTestScope.StartAsync(api.Url, nameof(AnExport_ThatEndsWithAnotherCode_FailsWithItsOutput));
        var sform = new SformSession(run.Scope, api.Url, "ConfigurationExportStepsSelfTests.NotFound", CancellationToken.None);

        var export = new ConfigurationExportSteps(sform);
        var failure = await Assert.That(async () => await export.ExportAsync(SelfTestScope.MachineOf(api.Url, "default"), Key, "first.json")).Throws<SformAssertionException>();
        await sform.CleanUpAsync(passed: false);

        await Assert.That(failure!.Message).Contains($"story config export {Key} --export first.json --format json did not succeed");
        await Assert.That(failure.Message).Contains($"The configuration for '{Key}' has not been found.");
    }

    [Test]
    public async Task AFile_ThatIsNoJsonObject_FailsWithItsName()
    {
        await using var api = new StubApi(request => request.Path.Contains("/configuration/" + Key, StringComparison.Ordinal)
            ? StubResponse.Json("""{ "AnnotationKey": "rst.selftest-export", "Version": 2, "Hash": "h2", "Content": [ "a", "b" ] }""")
            : StubResponse.NotFound);
        await using var run = await SelfTestScope.StartAsync(api.Url, nameof(AFile_ThatIsNoJsonObject_FailsWithItsName));
        var sform = new SformSession(run.Scope, api.Url, "ConfigurationExportStepsSelfTests.Array", CancellationToken.None);

        var export = new ConfigurationExportSteps(sform);
        var failure = await Assert.That(async () => await export.ExportAsync(SelfTestScope.MachineOf(api.Url, "default"), Key, "list.json")).Throws<SformAssertionException>();
        await sform.CleanUpAsync(passed: false);

        await Assert.That(failure!.Message).Contains("wrote list.json, which is not a JSON object but Array");
    }
}
