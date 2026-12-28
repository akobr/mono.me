using _42.Platform.Cli.Automation.Access;
using _42.Platform.Cli.Automation.Data;
using _42.Platform.Cli.Automation.Running;
using _42.Platform.Cli.AutomationTests.Probing;
using _42.Platform.Cli.AutomationTests.Tests.KeyValues;
using _42.Testing.UI.Automation;
using _42.Testing.UI.Automation.Runtime.TUnit;

namespace _42.Platform.Cli.AutomationTests.Tests.Configurations;

// Run: sform run <key> -- <command>, which starts the command with the resolved configuration as environment variables.
// The command is the probe (TestProbe), which prints the variables it is asked for. Every refusal starts nothing: the
// standard output, which belongs to the command, is empty. The cases have case files and no Testiny case.
[Area(Area.Configurations)]
public sealed class ConfigRunTests : CliTest
{
    // CFG-RUN-01: run starts the command with the resolved values, passes its input, output and exit code on, and writes
    // no value to a file.
    // As a ContributorWithSecrets, a secret pair and a configuration of <rst> with plain=<v>, db.port=5432 and
    // token=@<s>; run <rst> -- <probe> with an input, two arguments (one with a space and a quote) and --exit 7: the only
    // thing on the standard output is the probe's line, with PLAIN, DB__PORT and TOKEN resolved, the arguments as they
    // are and the input; the standard error has the probe's text and no value; the exit code is 7. No file of the working
    // directory or of SFORM_HOME has the secret or the value.
    [Test]
    [TestCase("CFG-RUN-01")]
    [UserRole(Role.Secrets)]
    [Covers("run", "arg0")]
    public async Task Run_StartsTheCommand_WithTheResolvedValues()
    {
        var (key, plain, secret) = await StoreConfigurationAsync();

        await Step(1, "Run sform run with a command");
        var run = await Sform(
            new SformRunOptions { Input = "typed line\n" },
            [.. InProject("run", key), "--", .. Probe("--env", "PLAIN", "--env", "DB__PORT", "--env", "TOKEN", "--input", "--error", "a word of the command", "--exit", "7", "first", "a \"quoted\" word")]);
        run.ShouldExitWith(7)
            .ShouldContain("a word of the command", SformStream.StdErr)
            .ShouldNotContain(secret, SformStream.StdErr)
            .ShouldNotContain(plain, SformStream.StdErr);
        await Assert.That(run.Lines.Count(line => line.Trim().Length > 0)).IsEqualTo(1).Because(run.Output);
        await Assert.That(TestProbe.Variable(run, "PLAIN")).IsEqualTo(plain);
        await Assert.That(TestProbe.Variable(run, "DB__PORT")).IsEqualTo("5432");
        await Assert.That(TestProbe.Variable(run, "TOKEN")).IsEqualTo(secret);
        await Assert.That(string.Join('|', TestProbe.Arguments(run))).IsEqualTo("first|a \"quoted\" word");
        await Assert.That(run.JsonNode()["input"]?.GetValue<string>().TrimEnd()).IsEqualTo("typed line");

        await Step(2, "Search the files of sform for the values");
        var files = await FilesWithAsync([run.WorkingDirectory, run.Home], secret, plain);
        await Verify("no file has a value of the configuration", async () => await Assert.That(files.Count).IsEqualTo(0).Because(string.Join(", ", files)));
    }

    // CFG-RUN-02: run --prefix puts the prefix in front of every variable name, and refuses one that is no name.
    // As a ContributorWithSecrets, the configuration of CFG-RUN-01: with --prefix APP_ the probe has APP_PLAIN and
    // APP_TOKEN, and neither PLAIN nor TOKEN; --prefix 1- ends with 2 and "--prefix must start with an ASCII letter …",
    // and starts nothing.
    [Test]
    [TestCase("CFG-RUN-02")]
    [UserRole(Role.Secrets)]
    [Covers("run", "--prefix")]
    public async Task Run_Prefix_NamesTheVariables()
    {
        var (key, plain, secret) = await StoreConfigurationAsync();

        await Step(1, "Run sform run --prefix APP_");
        var run = (await Sform([.. InProject("run", key, "--prefix", "APP_"), "--", .. Probe("--env", "APP_PLAIN", "--env", "APP_TOKEN", "--env", "PLAIN", "--env", "TOKEN")]))
            .ShouldSucceed();
        await Assert.That(TestProbe.Variable(run, "APP_PLAIN")).IsEqualTo(plain);
        await Assert.That(TestProbe.Variable(run, "APP_TOKEN")).IsEqualTo(secret);
        await Assert.That(TestProbe.Variable(run, "PLAIN")).IsNull();
        await Assert.That(TestProbe.Variable(run, "TOKEN")).IsNull();

        await Step(2, "Run sform run --prefix with a prefix that starts with a digit");
        await ShouldStartNothingAsync((await Sform([.. InProject("run", key, "--prefix", "1-"), "--", .. Probe()]))
            .ShouldExitWith(CliExit.WrongInput)
            .ShouldContain("--prefix must start with an ASCII letter", SformStream.StdErr));
    }

    // CFG-RUN-03: A variable that is set already keeps its value, unless --override is given.
    // As a ContributorWithSecrets, the configuration of CFG-RUN-01 and PLAIN=mine in the environment of sform: the probe
    // has PLAIN=mine and the secret in TOKEN, and the standard error names PLAIN ($.plain) as kept, without a value; with
    // --override the probe has the value of the configuration, and nothing is said.
    [Test]
    [TestCase("CFG-RUN-03")]
    [UserRole(Role.Secrets)]
    [Covers("run", "--override")]
    public async Task Run_VariableSetAlready_KeptUnlessOverride()
    {
        var (key, plain, secret) = await StoreConfigurationAsync();
        var options = new SformRunOptions { Environment = { ["PLAIN"] = "mine" } };

        await Step(1, "Run sform run with PLAIN set already");
        var kept = (await Sform(options, [.. InProject("run", key), "--", .. Probe("--env", "PLAIN", "--env", "TOKEN")]))
            .ShouldSucceed()
            .ShouldContain("Set already, and kept instead of the configuration (--override replaces them): PLAIN ($.plain).", SformStream.StdErr)
            .ShouldNotContain(plain, SformStream.StdErr);
        await Assert.That(TestProbe.Variable(kept, "PLAIN")).IsEqualTo("mine");
        await Assert.That(TestProbe.Variable(kept, "TOKEN")).IsEqualTo(secret);

        await Step(2, "Run sform run --override with PLAIN set already");
        var replaced = (await Sform(options, [.. InProject("run", key, "--override"), "--", .. Probe("--env", "PLAIN")]))
            .ShouldSucceed()
            .ShouldNotContain("Set already", SformStream.StdErr);
        await Assert.That(TestProbe.Variable(replaced, "PLAIN")).IsEqualTo(plain);
    }

    // CFG-RUN-04: A configuration with a reserved name or an unresolved binding starts nothing.
    // As a ContributorWithSecrets: <rst> has the member NODE_OPTIONS, and <rst2> token=@<missing key>.
    // run <rst> ends with 2, names NODE_OPTIONS ($.NODE_OPTIONS) and --prefix, never its value, and starts nothing; with
    // --prefix APP_ it starts the probe with APP_NODE_OPTIONS. run <rst2> ends with 2, names $.token as not resolved, and
    // starts nothing.
    [Test]
    [TestCase("CFG-RUN-04")]
    [UserRole(Role.Secrets)]
    [Covers("run", "--prefix")]
    public async Task Run_RefusedConfiguration_StartsNothing()
    {
        var reserved = CliData.ResponsibilityKey();
        var unresolved = CliData.ResponsibilityKey();
        var missing = CliData.KeyValueKey();
        var value = CliData.Value();
        (await Sform(InProject("story", "set", reserved))).ShouldSucceed();
        (await Sform(InProject("story", "set", unresolved))).ShouldSucceed();
        (await Sform(InProject("story", "config", "set", reserved, "-x", $"NODE_OPTIONS={value}"))).ShouldSucceed();
        (await Sform(InProject("story", "config", "set", unresolved, "-x", $"token=@{missing}"))).ShouldSucceed();

        await Step(1, "Run sform run on a configuration with NODE_OPTIONS");
        await ShouldStartNothingAsync((await Sform([.. InProject("run", reserved), "--", .. Probe("--env", "NODE_OPTIONS")]))
            .ShouldExitWith(CliExit.WrongInput)
            .ShouldContain("are never set: NODE_OPTIONS ($.NODE_OPTIONS). --prefix gives the variables other names.", SformStream.StdErr)
            .ShouldNotContain(value, SformStream.StdErr));

        await Step(2, "Run sform run --prefix APP_ on it");
        var prefixed = (await Sform([.. InProject("run", reserved, "--prefix", "APP_"), "--", .. Probe("--env", "APP_NODE_OPTIONS", "--env", "NODE_OPTIONS")])).ShouldSucceed();
        await Assert.That(TestProbe.Variable(prefixed, "APP_NODE_OPTIONS")).IsEqualTo(value);
        await Assert.That(TestProbe.Variable(prefixed, "NODE_OPTIONS")).IsNull();

        await Step(3, "Run sform run on a configuration with a binding to a missing key");
        await ShouldStartNothingAsync((await Sform([.. InProject("run", unresolved), "--", .. Probe("--env", "TOKEN")]))
            .ShouldExitWith(CliExit.WrongInput)
            .ShouldContain("These values are binding expressions that were not resolved: $.token.", SformStream.StdErr));
    }

    // CFG-RUN-05: A wrong command line starts nothing: the exit code and the message say why.
    // As a Reader: run <rst> without a command ends with 2 and "Please specify the command to start after --"; run <rst>
    // -- no-such-program-… with 2 and "is no program on the PATH"; run with no annotation key with 2; run <rst>
    // --github-env -- <probe> with -1 and "Unrecognized option '--github-env'"; run <rst> without a configuration with 2
    // and "The configuration for '<rst>' has not been found.". Nothing is on the standard output of any.
    [Test]
    [TestCase("CFG-RUN-05")]
    [UserRole(Role.Reader)]
    [Covers("run", "arg0")]
    public async Task Run_WrongCommandLine_StartsNothing()
    {
        var key = CliData.ResponsibilityKey();

        await Step(1, "Run sform run without a command");
        await ShouldStartNothingAsync((await Sform(InProject("run", key)))
            .ShouldExitWith(CliExit.WrongInput)
            .ShouldContain("Please specify the command to start after --", SformStream.StdErr));

        await Step(2, "Run sform run with a command that does not exist");
        await ShouldStartNothingAsync((await Sform([.. InProject("run", key), "--", "no-such-program-of-sform"]))
            .ShouldExitWith(CliExit.WrongInput)
            .ShouldContain("'no-such-program-of-sform' is no program on the PATH.", SformStream.StdErr));

        await Step(3, "Run sform run with a key that is no annotation key");
        await ShouldStartNothingAsync((await Sform([.. InProject("run", "no-key"), "--", .. Probe()]))
            .ShouldExitWith(CliExit.WrongInput)
            .ShouldContain("Please specify a valid annotation key", SformStream.StdErr));

        await Step(4, "Run sform run with an option of config export");
        await ShouldStartNothingAsync((await Sform([.. InProject("run", key, "--github-env"), "--", .. Probe()]))
            .ShouldExitWith(CliExit.InputParsing)
            .ShouldContain("Unrecognized option '--github-env'", SformStream.StdErr));

        await Step(5, "Run sform run for a key without a configuration");
        await ShouldStartNothingAsync((await Sform([.. InProject("run", key), "--", .. Probe()]))
            .ShouldExitWith(CliExit.WrongInput)
            .ShouldContain($"The configuration for '{key}' has not been found.", SformStream.StdErr));
    }

    // CFG-RUN-06: A Contributor, who may not read secrets, starts nothing when the configuration has one.
    // In the disposable project the Owner stores a secret <s> and a configuration of <rst> with plain=<v> and token=@<s>,
    // and grants a second pool user Contributor there. run <rst> as the Contributor ends with 2, names $.token and the
    // ContributorWithSecrets role, has no value, and starts nothing; the Owner's run gets the secret.
    [Test]
    [TestCase("CFG-RUN-06")]
    [UserRole(Role.Owner)]
    [DisposableProject]
    [Covers("run")]
    public async Task Run_SecretAsContributor_Refused()
    {
        await CreateDisposableProjectAsync();
        var (key, plain, secret) = await StoreConfigurationAsync();
        var contributor = await AsGrantedUserAsync(PlatformRoles.Contributor);

        await Step(1, "Run sform run as the Contributor");
        await ShouldStartNothingAsync((await contributor.Sform([.. InProject("run", key), "--", .. Probe("--env", "TOKEN")]))
            .ShouldExitWith(CliExit.WrongInput)
            .ShouldContain("These values are binding expressions that were not resolved: $.token. The key/value pair does not exist, or it is a secret that you may not read: a user needs the ContributorWithSecrets role on the project", SformStream.StdErr)
            .ShouldNotContain(plain, SformStream.StdErr)
            .ShouldNotContain(secret, SformStream.StdErr));

        await Step(2, "Run sform run as the Owner");
        var run = (await Sform([.. InProject("run", key), "--", .. Probe("--env", "TOKEN")])).ShouldSucceed();
        await Assert.That(TestProbe.Variable(run, "TOKEN")).IsEqualTo(secret);
    }

    // CFG-RUN-07: A machine runs a command with its secrets, and starts nothing when the project gives it none.
    // In the disposable project the Owner enables federated machines next to those with an API key (machine-auth -k
    // ApiKey,Federated), gives secrets to any machine (kv policy set --secrets-for any), stores the configuration of
    // CFG-RUN-06 and creates an API key machine with -r --scope SecretsRead. run <rst> as the machine gives the probe the
    // secret. After kv policy set --secrets-for federated it ends with 2, says that the API withheld the secrets
    // (federation-required), and starts nothing. The API caches the policy for a minute per instance, so the runs are
    // repeated until it applies.
    [Test]
    [TestCase("CFG-RUN-07")]
    [UserRole(Role.Owner)]
    [DisposableProject]
    [Covers("run")]
    public async Task Run_AsMachine_NeedsTheSecretsOfTheProject()
    {
        await CreateDisposableProjectAsync();
        (await Sform(InProject("account", "machine", "machine-auth", "-k", "ApiKey,Federated"))).ShouldSucceed();
        (await Sform(InProject("story", "kv", "policy", "set", "--secrets-for", "any"))).ShouldSucceed();
        var (key, _, secret) = await StoreConfigurationAsync();
        var machine = AsMachine((await CreateMachineAsync("-k", "ApiKey", "-r", "--scope", "SecretsRead")).ApiKeyCredentials);
        string[] command = ["run", key, "--", .. Probe("--env", "TOKEN")];

        await Step(1, "Run sform run as the machine");
        var run = (await EventuallyAsync(() => Sform(machine, command), result => result.Succeeded, KeyValuesSupportA.PolicyCacheWait)).ShouldSucceed();
        await Assert.That(TestProbe.Variable(run, "TOKEN")).IsEqualTo(secret);

        await Step(2, "Run sform story kv policy set --secrets-for federated");
        (await Sform(InProject("story", "kv", "policy", "set", "--secrets-for", "federated"))).ShouldSucceed();

        await Step(3, "Run sform run as the machine again");
        var refused = await EventuallyAsync(() => Sform(machine, command), result => !result.Succeeded, KeyValuesSupportA.PolicyCacheWait);
        await ShouldStartNothingAsync(refused
            .ShouldExitWith(CliExit.WrongInput)
            .ShouldContain("The API withheld the secrets of the configuration (federation-required)", SformStream.StdErr)
            .ShouldNotContain(secret, SformStream.StdErr));
    }

    // CFG-RUN-08: run takes its project from --projectKey and its view from -v or --view.
    // The Owner creates the disposable project <B>, sets the target project <A> as the default (account set -p <A>), and
    // stores a=1 on <rst> in a generated view <view> of <B>. run <rst> with --projectKey <B> --view <view>, and with
    // --projectKey <B> -v <view>, gives the probe A=1; without them, in <A>, and in the view default of <B>, it ends with
    // 2 and "The configuration for '<rst>' has not been found.".
    [Test]
    [TestCase("CFG-RUN-08")]
    [UserRole(Role.Owner)]
    [DisposableProject]
    [Covers("run", "--projectKey", "-v", "--view")]
    public async Task Run_ContextOptions_TargetProjectAndView()
    {
        var b = await CreateDisposableProjectAsync(actInIt: false);
        var view = CliData.ViewName();
        var key = CliData.ResponsibilityKey();
        (await Sform("account", "set", "-p", Target.ProjectKey)).ShouldSucceed();
        (await Sform(ConfigOutput.In(b, view, "story", "set", key))).ShouldSucceed();
        (await Sform(ConfigOutput.In(b, view, "story", "config", "set", key, "-x", "a=1"))).ShouldSucceed();

        await Step(1, "Run sform run with --projectKey and --view");
        await ShouldHaveA("--projectKey", b, "--view", view);

        await Step(2, "Run sform run with --projectKey and -v");
        await ShouldHaveA("--projectKey", b, "-v", view);

        await Step(3, "Run sform run in the default project, and in the view default of the other");
        await ShouldNotBeFound();
        await ShouldNotBeFound("--projectKey", b);

        async Task ShouldHaveA(params string[] context)
        {
            var run = (await Sform(["run", key, .. context, "--", .. Probe("--env", "A")])).ShouldSucceed();
            await Assert.That(TestProbe.Variable(run, "A")).IsEqualTo("1");
        }

        async Task ShouldNotBeFound(params string[] context)
        {
            await ShouldStartNothingAsync((await Sform(["run", key, .. context, "--", .. Probe("--env", "A")]))
                .ShouldExitWith(CliExit.WrongInput)
                .ShouldContain($"The configuration for '{key}' has not been found.", SformStream.StdErr));
        }
    }

    // The probe prints a line when it starts, whatever it is asked for.
    private static async Task ShouldStartNothingAsync(SformResult run)
    {
        await Assert.That(run.PlainStdOut.Trim()).IsEmpty().Because("the command must not start: " + run.Output);
    }

    // The probe and the dotnet host that runs it, whose paths are those of the machine that runs the tests, as <probe> and
    // <dotnet> in the output model.
    private string[] Probe(params string[] options)
    {
        var command = TestProbe.Command(options);
        Placeholders.Set("dotnet", command[0]);
        Placeholders.Set("probe", command[1]);
        return command;
    }

    // <rst> with plain=<v>, db.port=5432 and token=@<s> in the acting project, <s> a new secret pair.
    private async Task<(string Key, string Plain, string Secret)> StoreConfigurationAsync()
    {
        var key = CliData.ResponsibilityKey();
        var pair = CliData.KeyValueKey();
        var secret = CliData.SecretValue();
        var plain = CliData.Value();
        AddSecret(secret);
        (await Sform(InProject("story", "set", key))).ShouldSucceed();
        (await Sform(new SformRunOptions { Secrets = [secret] }, InProject("story", "kv", "set", pair, secret, "--secret"))).ShouldSucceed();
        (await Sform(InProject("story", "config", "set", key, "-x", $"plain={plain}", "-x", "db.port=5432", "-x", $"token=@{pair}"))).ShouldSucceed();
        return (key, plain, secret);
    }

    // The files below the directories that hold one of the values.
    private async Task<IReadOnlyList<string>> FilesWithAsync(IEnumerable<string> directories, params string[] values)
    {
        var found = new List<string>();
        foreach (var file in directories.Where(FileSystem.Directory.Exists).SelectMany(directory => FileSystem.Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)))
        {
            var text = await FileSystem.File.ReadAllTextAsync(file);
            if (values.Any(value => text.Contains(value, StringComparison.Ordinal)))
            {
                found.Add(file);
            }
        }

        return found;
    }
}
