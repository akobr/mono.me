using System.IO.Abstractions;
using System.Text.Json.Nodes;
using _42.Platform.Cli.Automation.Data;
using _42.Platform.Cli.Automation.Running;
using _42.Platform.Cli.AutomationTests.Tests.Schemas;
using _42.Testing.UI.Automation;
using _42.Testing.UI.Automation.Runtime;
using _42.Testing.UI.Automation.Runtime.Browsers;
using _42.Testing.UI.Automation.Runtime.Data;
using _42.Testing.UI.Automation.Runtime.Models;
using _42.Testing.UI.Automation.Runtime.Reporting;
using _42.Testing.UI.Automation.Runtime.Settings;

namespace _42.Platform.Cli.AutomationTests.SelfTests;

// The input and output models of the suite without a target: the pilot's variants (SchemaRestoreTests.json) filled as
// its test fills them, the names CliData gives what it generates, the patterns of testsettings.json (Output:Normalize)
// on lines that sform prints, and a secret that a test registers after the run that printed it. An output model is
// built by a session and a scope of their own over the committed testsettings.json.
[Category(CliCategories.SelfTest)]
public sealed class ModelSelfTests
{
    // Each variant binds, and once the test named <rst> (and <unt> for type and descendant) its model has no placeholder
    // left.
    [Test]
    public async Task ThePilotsVariants_BindAndFill_WithNoPlaceholderLeft()
    {
        var rows = SchemaRestoreTests.Kinds().ToList();

        await Assert.That(string.Join(' ', rows.Select(row => row.DisplayName))).IsEqualTo("Schema_Restore(type) Schema_Restore(annotation) Schema_Restore(descendant)");
        foreach (var row in rows)
        {
            var placeholders = new PlaceholderMap();
            var data = new CliData(new SeededData(7, row.DisplayName!), "20261222-101500-abcd", placeholders);
            var rst = placeholders.Set("rst", data.ResponsibilityKey());
            if (row.Data.Kind != SchemaKind.Annotation)
            {
                placeholders.Set("unt", data.UnitKeyOf(rst));
            }

            var model = placeholders.Fill(row.Data);

            string[] texts = [.. model.Annotations, .. model.Address, model.Configured, model.Schemas.V1.ToJsonString(), model.Schemas.V2.ToJsonString(), model.Configuration.ToJsonString()];
            await Assert.That(string.Join(' ', texts)).DoesNotContain("<");
            await Assert.That(model.Annotations).Contains(rst);
            await Assert.That(model.Annotations).Contains(model.Configured);
        }
    }

    [Test]
    public async Task CliData_NamesEachKindItGenerates_InTheOrderOfTheCalls()
    {
        var placeholders = new PlaceholderMap();
        var data = new CliData(new SeededData(7, "ModelSelfTests"), "20261222-101500-abcd", placeholders);

        var responsibility = data.ResponsibilityKey();
        var unit = data.UnitKeyOf(responsibility);
        string[] names = [data.OrganizationName(), data.ProjectName(), data.ViewName(), data.MachineName(), data.KeyValueKey(), data.LabelName(), data.Value(), data.EnvironmentPrefix()];
        var secret = CliData.SecretValue();

        await Assert.That(string.Join(' ', placeholders.Values.Keys))
            .IsEqualTo("<part-1> <rst-1> <part-2> <unt-1> <org-1> <prj-1> <view-1> <mach-1> <kv-1> <label-1> <value-1> <prefix-1>");
        await Assert.That(string.Join(' ', placeholders.Values.Values))
            .IsEqualTo(string.Join(' ', [responsibility.Split('.')[1], responsibility, unit.Split('.')[2], unit, .. names]));
        await Assert.That(placeholders.Values.Values).DoesNotContain(secret);

        // The longest value first: a whole key is its own name, a part alone (as a tree prints it) the part's.
        await Assert.That(placeholders.Normalize($"{unit} under {responsibility.Split('.')[1]}")).IsEqualTo("<unt-1> under <part-1>");
    }

    [Test]
    public async Task ThePatternsOfTestsettings_HideTheTimesDatesAccountAndVersion_ThatSformPrints()
    {
        using var sandbox = new SelfTestSandbox();
        var version = await sandbox.RunAsync("--version");
        version.ShouldSucceed();
        var printed = Printed(
            "sform account",
            "Account ID: #user_01M6CQD2N4BDN7ATA6M3BFMH14",
            "  2026-12-22 14:05  rst.cli-a  Updated",
            "Changed: 2026-12-22 14:05:33.1234567Z",
            "Changed: 2026-12-22 14:05:33.1234567 +01:00",
            "Not after: 2027-12-22");

        await using var run = await ModelRun.StartAsync();
        run.Scope.Output.ObserveCommand(version.ToCommandOutput());
        run.Scope.Output.ObserveCommand(printed.ToCommandOutput());
        var observations = OutputModelFile.Read(await run.EndAsync()).Steps.Single().Observations;

        await Assert.That(StdOut(observations["sform --version"])).IsEqualTo("<version>");
        await Assert.That(StdOut(observations["sform account"]))
            .IsEqualTo("Account ID: #<account>\n  <time>  rst.cli-a  Updated\nChanged: <time>\nChanged: <time>\nNot after: <date>");
    }

    // Which stages the polls of --wait see differs from run to run, so the output model has none; the end stays.
    [Test]
    public async Task TheProgressOfAPurge_IsNotInTheOutputModel()
    {
        var printed = Printed(
            "sform account points purge acme.web --yes --wait",
            "  pending",
            "  purging",
            "  purging: Machines",
            "  purging: Data",
            "  purged");

        await using var run = await ModelRun.StartAsync();
        run.Scope.Output.ObserveCommand(printed.ToCommandOutput());
        var observations = OutputModelFile.Read(await run.EndAsync()).Steps.Single().Observations;

        await Assert.That(StdOut(observations["sform account points purge acme.web --yes --wait"])).IsEqualTo("  pending\n  purged");
    }

    [Test]
    public async Task ASecretRegisteredAfterItsRun_IsNotInTheBuiltModel()
    {
        // Over two lines, as a key that sform prints: only the whole text of the run finds it.
        const string secret = "a-secret-of-the-run\nand-its-second-line";
        await using var run = await ModelRun.StartAsync();
        run.Scope.Output.ObserveCommand(Printed("sform story key-value get cli_a.b --reveal -p cli-tests.automation -v default", "Value:", secret).ToCommandOutput());

        run.Scope.AddSecret(secret);
        var json = await run.EndAsync();

        await Assert.That(json).DoesNotContain("a-secret-of-the-run");
        await Assert.That(json).DoesNotContain("and-its-second-line");
        var observations = OutputModelFile.Read(json).Steps.Single().Observations;
        var (name, command) = observations.Single();
        await Assert.That(name).IsEqualTo("sform story key-value get cli_a.b --reveal -p <organization>.<project> -v default");
        await Assert.That(StdOut(command)).IsEqualTo("Value:\n***");
    }

    // A pseudo terminal has one screen with both streams: the command is that screen alone, with no stdout beside it.
    [Test]
    public async Task ATerminalRun_IsItsScreenAlone()
    {
        var terminal = new SformResult(["project", "settings"], "sform project settings", 0, "Time zone: Europe/Prague\nSaved.\n", string.Empty, [], TimeSpan.Zero, true, ".", ".");

        var command = terminal.ToCommandOutput();
        await using var run = await ModelRun.StartAsync();
        run.Scope.Output.ObserveCommand(command);
        var observation = OutputModelFile.Read(await run.EndAsync()).Steps.Single().Observations["sform project settings"]!.AsObject();

        await Assert.That(command.Screen).IsEqualTo(terminal.PlainStdOut);
        await Assert.That(command.StdOut).IsEmpty();
        await Assert.That(command.StdErr).IsEmpty();
        await Assert.That(string.Join(' ', observation.Select(property => property.Key))).IsEqualTo("kind exitCode screen");
        await Assert.That(string.Join('\n', observation["screen"]!.AsArray().Select(line => line!.GetValue<string>()))).IsEqualTo("Time zone: Europe/Prague\nSaved.");
    }

    // The lines of a command's standard output in the model, one text.
    private static string StdOut(JsonNode? command)
    {
        return string.Join('\n', command!["stdout"]!.AsArray().Select(line => line!.GetValue<string>()));
    }

    // A finished run of the command line that printed the lines.
    private static SformResult Printed(string commandLine, params string[] lines)
    {
        return new SformResult(commandLine.Split(' ')[1..], commandLine, 0, string.Join('\n', lines) + "\n", string.Empty, [], TimeSpan.Zero, false, ".", ".");
    }

    // A session and a scope over the suite's committed testsettings.json in a temporary folder, removed at the end: the
    // target is a closed port of the loopback, which nothing calls; no user is leased and no browser starts. The names
    // of the target are CliAutomationSetup's.
    private sealed class ModelRun : IAsyncDisposable
    {
        private readonly IFileSystem fileSystem;
        private readonly string root;
        private readonly AutomationSession session;

        private ModelRun(IFileSystem fileSystem, string root, AutomationSession session, TestScope scope)
        {
            this.fileSystem = fileSystem;
            this.root = root;
            this.session = session;
            Scope = scope;
        }

        public TestScope Scope { get; }

        public static async Task<ModelRun> StartAsync()
        {
            IFileSystem fileSystem = new FileSystem();
            var root = fileSystem.Path.Combine(fileSystem.Path.GetTempPath(), "sform-models-" + Guid.NewGuid().ToString("N")[..12]);
            fileSystem.Directory.CreateDirectory(root);
            try
            {
                fileSystem.File.Copy(fileSystem.Path.Combine(AppContext.BaseDirectory, "testsettings.json"), fileSystem.Path.Combine(root, "testsettings.json"));
                var settings = UiAutomationSettingsLoader.Load(new UiAutomationSettingsOptions
                {
                    BaseDirectory = root,
                    FileSystem = fileSystem,
                    EnvironmentVariables = new Dictionary<string, string?> { ["UITESTS_Target__BaseUrl"] = "http://127.0.0.1:9/api" },
                });
                var session = await AutomationSession.StartAsync(settings, new AutomationSessionOptions
                {
                    FileSystem = fileSystem,
                    RunId = "20261222-101500-abcd",
                    Environment = new RunEnvironment(null, null, null, null, "selftest"),
                    BrowserProviderStart = BrowserProviderStart.OnFirstLease,
                    BrowserProviderFactory = (_, _) => throw new InvalidOperationException("A self test of the models opens no browser."),
                    TargetPlaceholders = new CliAutomationSetup().TargetPlaceholders,
                });

                var test = new TestIdentity($"{nameof(ModelSelfTests)}/Run", "Run", typeof(ModelSelfTests).FullName!, "Run", "selftest", [], []);
                var scope = TestScope.Create(session, test, new TestScopeOptions { LeaseUser = false, Browser = false });
                await scope.BeginAsync();
                return new ModelRun(fileSystem, root, session, scope);
            }
            catch
            {
                fileSystem.Directory.Delete(root, recursive: true);
                throw;
            }
        }

        // Ends the scope, which builds and writes output.json, and returns the file's text.
        public async Task<string> EndAsync()
        {
            await Scope.EndAsync(TestOutcome.Passed, report: false);
            return await fileSystem.File.ReadAllTextAsync(fileSystem.Path.Combine(Scope.Artifacts.Directory, OutputModelFile.FileName));
        }

        public async ValueTask DisposeAsync()
        {
            await session.DisposeAsync();
            try
            {
                fileSystem.Directory.Delete(root, recursive: true);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // a file still held; the temporary folder is cleaned by the system
            }
        }
    }
}
