using _42.Platform.Cli.Automation.Running;
using _42.Platform.Cli.AutomationTests.Probing;

namespace _42.Platform.Cli.AutomationTests.SelfTests;

// sform run end to end without a target: the built sform reads a configuration from a stub of the API as a machine with an
// API key and starts the probe (TestProbe) with it. It shows that the probe is built and found, that its line reaches the
// test, what no target shows on demand (the API withholds the secrets of a read), and that a value is in no file after a
// run.
[Category(CliCategories.SelfTest)]
public sealed class RunThroughSformSelfTests
{
    private const string Key = "exe.selftest.run.local";
    private const string Secret = "s3cret-of-the-stub";

    [Test]
    public async Task Run_StartsTheProbe_AndWritesNoValue()
    {
        await using var api = Api($$"""{ "db": { "host": "localhost" }, "token": "{{Secret}}" }""");
        using var sandbox = new SelfTestSandbox();

        var run = await RunAsync(sandbox, api, new SformRunOptions { Input = "typed" }, "--env", "DB__HOST", "--env", "TOKEN", "--input", "--exit", "7");

        run.ShouldExitWith(7).ShouldNotContain(Secret, SformStream.StdErr);
        await Assert.That(TestProbe.Variable(run, "DB__HOST")).IsEqualTo("localhost");
        await Assert.That(TestProbe.Variable(run, "TOKEN")).IsEqualTo(Secret);
        await Assert.That(run.JsonNode()["input"]!.GetValue<string>()).IsEqualTo("typed");
        await Assert.That(api.Requests.Select(request => $"{request.Method} {request.Path}"))
            .IsEquivalentTo(new[] { $"GET /api/v1/selftest/editor/default/configuration/{Key}/resolved" });

        var files = new[] { sandbox.Home.Path, sandbox.WorkingDirectory }
            .SelectMany(directory => sandbox.FileSystem.Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories));
        foreach (var file in files)
        {
            await Assert.That(await sandbox.FileSystem.File.ReadAllTextAsync(file)).DoesNotContain(Secret).Because(file);
        }
    }

    [Test]
    public async Task Run_SecretsWithheld_StartsNothing()
    {
        await using var api = Api("""{ "plain": "a value", "token": "@app.token" }""", withheld: "step-up-required");
        using var sandbox = new SelfTestSandbox();

        var run = await RunAsync(sandbox, api, new SformRunOptions(), "--env", "TOKEN");

        run.ShouldExitWith(CliExit.WrongInput)
            .ShouldContain("The API withheld the secrets of the configuration (step-up-required)", SformStream.StdErr)
            .ShouldContain("Secrets need a recent sign-in", SformStream.StdErr)
            .ShouldNotContain("a value", SformStream.StdErr);
        await Assert.That(run.PlainStdOut.Trim()).IsEmpty();
    }

    [Test]
    public async Task Run_BindingNotResolved_StartsNothing()
    {
        await using var api = Api("""{ "plain": "a value", "token": "@app.token" }""");
        using var sandbox = new SelfTestSandbox();

        var run = await RunAsync(sandbox, api, new SformRunOptions(), "--env", "TOKEN");

        run.ShouldExitWith(CliExit.WrongInput)
            .ShouldContain("These values are binding expressions that were not resolved: $.token.", SformStream.StdErr)
            .ShouldNotContain("a value", SformStream.StdErr);
        await Assert.That(run.PlainStdOut.Trim()).IsEmpty();
    }

    // The resolved and the effective read of the configuration: one version with the same content.
    private static StubApi Api(string content, string? withheld = null)
    {
        return new StubApi(request =>
        {
            var path = request.Path.Split('?')[0];
            if (!path.Contains($"/configuration/{Key}", StringComparison.Ordinal))
            {
                return StubResponse.NotFound;
            }

            var answer = StubResponse.Json($$"""{ "AnnotationKey": "{{Key}}", "Version": 1, "Hash": "h1", "Content": {{content}} }""");
            return withheld is not null && path.EndsWith("/resolved", StringComparison.Ordinal)
                ? answer with { Headers = new Dictionary<string, string> { ["X-2S-Secrets-Withheld"] = withheld } }
                : answer;
        });
    }

    private static Task<SformResult> RunAsync(SelfTestSandbox sandbox, StubApi api, SformRunOptions options, params string[] probe)
    {
        return sandbox.Runner.RunAsync(
            ["run", Key, "--", .. TestProbe.Command(probe)],
            options with { Machine = SelfTestScope.MachineOf(api.Url, "default"), Home = sandbox.Home });
    }
}
