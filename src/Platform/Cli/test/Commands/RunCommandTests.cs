using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using _42.Platform.Cli.Commands;
using _42.Platform.Cli.Commands.Configuration;
using _42.Platform.Cli.Services.Processes;
using _42.Platform.Cli.Telemetry;
using _42.Platform.Cli.UnitTests.Telemetry;
using _42.Platform.Storyteller.Sdk;
using McMaster.Extensions.CommandLineUtils;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Newtonsoft.Json.Linq;
using Shouldly;
using Xunit;
using ConfigurationModel = _42.Platform.Storyteller.Sdk.Configuration;

namespace _42.Platform.Cli.UnitTests.Commands;

// sform run <key> -- <command>: what it refuses, and the variables of the command it leaves for Program. Nothing is started
// here (RunCommandProcessTests do). Every message goes to the inner console's Error, and none holds a value.
public class RunCommandTests
{
    private const string Key = "exe.shop.web.prod";
    private const string Resolved = """{ "db": { "host": "db.local", "password": "s3cr3t-value", "port": 5432 } }""";

    private readonly AnnotationCommandFixture _fixture = new();
    private readonly Mock<IConfigurationsApiClient> _api = new(MockBehavior.Strict);
    private readonly Mock<ICommandLauncher> _launcher = new(MockBehavior.Strict);
    private readonly MockFileSystem _fileSystem = new();
    private readonly StringWriter _out = new();
    private readonly StringWriter _error = new();
    private readonly ProcessStartInfo _command = new("node");
    private ProcessStartInfo? _launched;

    public RunCommandTests()
    {
        _fixture.InnerConsole.SetupGet(console => console.Out).Returns(_out);
        _fixture.InnerConsole.SetupGet(console => console.Error).Returns(_error);
        _command.Environment.Clear();
        ProcessStartInfo? command = _command;
        string? problem = null;
        _launcher.Setup(launcher => launcher.TryPrepare(It.IsAny<string>(), It.IsAny<IReadOnlyList<string>>(), out command, out problem)).Returns(true);
        _launcher.Setup(launcher => launcher.Launch(It.IsAny<ProcessStartInfo>())).Callback((ProcessStartInfo started) => _launched = started);
    }

    public static TheoryData<string[], string> InvalidCommandLines => new()
    {
        { [], "Please specify a valid annotation key; 'sform assist key' explains them." },
        { ["--", "node"], "Please specify a valid annotation key; 'sform assist key' explains them." },
        { ["npm", "run", "dev"], "Please specify a valid annotation key; 'sform assist key' explains them." },
        { [Key], "Please specify the command to start after --, for example: sform run exe.shop.web.production -- npm run dev" },
        { [Key, "--"], "Please specify the command to start after --, for example: sform run exe.shop.web.production -- npm run dev" },
        { [Key, "--", string.Empty], "Please specify the command to start after --, for example: sform run exe.shop.web.production -- npm run dev" },
        { [Key, "--prefix", "1APP", "--", "node"], "--prefix must start with an ASCII letter and hold only ASCII letters, digits and '_', for example APP_." },
        { [Key, "--prefix", "APP-", "--", "node"], "--prefix must start with an ASCII letter and hold only ASCII letters, digits and '_', for example APP_." },
    };

    public static TheoryData<string[], string[]> CommandLines => new()
    {
        { [Key, "--", "npm", "run", "dev"], ["npm", "run", "dev"] },
        { [Key, "npm", "run", "dev", "--", "--port", "3"], ["npm", "run", "dev", "--", "--port", "3"] },
        { [Key, "--", "npm", "run", "dev", "--", "--port", "3"], ["npm", "run", "dev", "--", "--port", "3"] },
        { [Key, "--override", "node", "-v", "--help", "-p", "x"], ["node", "-v", "--help", "-p", "x"] },
        { ["--override", Key, "--", "node", "--prefix", "@file", "--version"], ["node", "--prefix", "@file", "--version"] },
        { [Key, "--", "node", "--", "a b", string.Empty], ["node", "--", "a b", string.Empty] },
    };

    [Theory]
    [MemberData(nameof(InvalidCommandLines))]
    public async Task AnInvalidCommandLine_IsWrongInput_WithoutACall(string[] args, string message)
    {
        var exitCode = await Execute(args);

        ShouldHaveRefused(exitCode, message);
        _api.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData("--port", Key, "--port", "3000")]
    [InlineData("--port", Key, "--port", "3000", "--", "node")]
    [InlineData("--resolved", Key, "--resolved", "--", "node")]
    [InlineData("-x", Key, "--", "-x")]
    public async Task AnUnknownOption_IsNoCommand(string option, params string[] args)
    {
        var exception = await Should.ThrowAsync<UnrecognizedCommandParsingException>(() => Execute(args));

        exception.Message.ShouldBe($"Unrecognized option '{option}'; the options of the command follow it, for example: sform run exe.shop.web.production -- npm run dev");
        CommandPath.Of(exception.Command).ShouldBe(RunCommand.PATH);
        _launched.ShouldBeNull();
        _api.VerifyNoOtherCalls();
    }

    // With the -- and without it, as PowerShell drops the first one in front of a script; the options after the program are
    // those of the command, also the ones that sform run has.
    [Theory]
    [MemberData(nameof(CommandLines))]
    public async Task TheCommand_IsWhatFollows(string[] args, string[] command)
    {
        SetupResolved(Resolved);

        var exitCode = await Execute(args);

        exitCode.ShouldBe(ExitCodes.SUCCESS, _error.ToString());
        ProcessStartInfo? prepared;
        string? problem;
        var program = command[0];
        var expected = command[1..];
        _launcher.Verify(launcher => launcher.TryPrepare(program, It.Is<IReadOnlyList<string>>(arguments => arguments.SequenceEqual(expected)), out prepared, out problem), Times.Once);
        _launched.ShouldBeSameAs(_command);
    }

    [Fact]
    public async Task AProgramThatIsNotFound_IsWrongInput_WithoutACall()
    {
        ProcessStartInfo? command = null;
        var problem = "'npx' is no program on the PATH.";
        _launcher.Setup(launcher => launcher.TryPrepare("npx", It.IsAny<IReadOnlyList<string>>(), out command, out problem!)).Returns(false);

        var exitCode = await Execute(Key, "--", "npx", "vite");

        ShouldHaveRefused(exitCode, "'npx' is no program on the PATH.");
        _api.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task TheValues_BecomeVariables_ByTheRulesOfTheEnvFormat()
    {
        SetupResolved("""{ "db": { "host": "db.local", "password": "s3cr3t-value", "port": 5432 }, "tags": ["a", "b"], "log-level.default": "Debug", "on": true, "none": null, "empty": "" }""");

        var exitCode = await Execute(Key, "--", "node");

        exitCode.ShouldBe(ExitCodes.SUCCESS);
        Variables().ShouldBe(new Dictionary<string, string?>
        {
            ["DB__HOST"] = "db.local",
            ["DB__PASSWORD"] = "s3cr3t-value",
            ["DB__PORT"] = "5432",
            ["TAGS__0"] = "a",
            ["TAGS__1"] = "b",
            ["LOG-LEVEL.DEFAULT"] = "Debug",
            ["ON"] = "true",
            ["EMPTY"] = string.Empty,
        });
        ShouldBeSilent();
        _api.Verify(api => api.GetResolvedConfigurationConditionalAsync("org1", "proj1", "default", Key, null, It.IsAny<CancellationToken>()), Times.Once);
        _api.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Prefix_StandsInFrontOfEveryName()
    {
        SetupResolved(Resolved);

        var exitCode = await Execute(Key, "--prefix", "app_", "--", "node");

        exitCode.ShouldBe(ExitCodes.SUCCESS);
        Variables().Keys.ShouldBe(["APP_DB__HOST", "APP_DB__PASSWORD", "APP_DB__PORT"], ignoreOrder: true);
        ShouldBeSilent();
    }

    [Fact]
    public async Task ASetVariable_Wins_AndIsNamedWhenItDiffers()
    {
        SetupResolved(Resolved);
        _command.Environment["DB__HOST"] = "localhost";
        _command.Environment["DB__PORT"] = "5432";
        _command.Environment["OTHER"] = "kept";

        var exitCode = await Execute(Key, "--", "node");

        exitCode.ShouldBe(ExitCodes.SUCCESS);
        Variables().ShouldBe(new Dictionary<string, string?> { ["DB__HOST"] = "localhost", ["DB__PASSWORD"] = "s3cr3t-value", ["DB__PORT"] = "5432", ["OTHER"] = "kept" }, ignoreOrder: true);
        _error.ToString().ShouldBe("Set already, and kept instead of the configuration (--override replaces them): DB__HOST ($.db.host).\n");
        _out.ToString().ShouldBeEmpty();
    }

    [Fact]
    public async Task Override_LetsTheConfigurationWin()
    {
        SetupResolved(Resolved);
        _command.Environment["DB__HOST"] = "localhost";

        var exitCode = await Execute(Key, "--override", "--", "node");

        exitCode.ShouldBe(ExitCodes.SUCCESS);
        Variables()["DB__HOST"].ShouldBe("db.local");
        ShouldBeSilent();
    }

    // As the system compares them: DB__HOST is Db__Host on Windows, and another variable elsewhere.
    [Fact]
    public async Task TheCaseOfAName_CountsAsForTheSystem()
    {
        SetupResolved("""{ "db": { "host": "db.local" } }""");
        _command.Environment["Db__Host"] = "localhost";

        var exitCode = await Execute(Key, "--", "node");

        exitCode.ShouldBe(ExitCodes.SUCCESS);
        _command.Environment["DB__HOST"].ShouldBe(OperatingSystem.IsWindows() ? "localhost" : "db.local");
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{ "none": null }""")]
    public async Task AnEmptyConfiguration_StartsTheCommand_AndSaysSo(string content)
    {
        SetupResolved(content);

        var exitCode = await Execute(Key, "--", "node");

        exitCode.ShouldBe(ExitCodes.SUCCESS);
        _launched.ShouldBeSameAs(_command);
        Variables().ShouldBeEmpty();
        _error.ToString().ShouldBe($"The configuration for '{Key}' has no values; the command starts without variables of it.\n");
    }

    [Theory]
    [InlineData("mtls-required", "only to machines with a certificate")]
    [InlineData("federation-required", "only to federated machines")]
    [InlineData("actor-restricted", "read it with a sign-in of your own")]
    [InlineData("step-up-required", "Secrets need a recent sign-in")]
    [InlineData("something-new", "are their expressions.\n")]
    public async Task WithheldSecrets_AreRefused_WithTheRemedyOfTheReason(string reason, string remedy)
    {
        const string content = """{ "db": { "host": "db.local", "password": "@(db.password, vault)" } }""";
        SetupResolved(content, withheld: reason);
        SetupEffective(content);

        var exitCode = await Execute(Key, "--", "node");

        exitCode.ShouldBe(ExitCodes.ERROR_WRONG_INPUT);
        _launched.ShouldBeNull();
        _error.ToString().ShouldStartWith($"The API withheld the secrets of the configuration ({reason}): the values of secret bindings are their expressions.");
        _error.ToString().ShouldContain(remedy);
        ShouldNotRevealAValue();
    }

    // The API names a caller it would give no secrets, whatever the configuration holds: one without secrets is whole.
    [Theory]
    [InlineData("""{ "db": { "host": "db.local" }, "mail": "ada@example.com" }""", """{ "db": { "host": "@db.host" }, "mail": "ada@example.com" }""")]
    [InlineData("""{ "db": { "host": "db.local" }, "mail": "ada@example.com" }""", """{ "db": { "$binding": "jsone", "$definition": { "host": { "$eval": "host" } }, "$context": { "host": "db.local" } }, "mail": "ada@example.com" }""")]
    [InlineData("""{ "db": { "host": "db.local" }, "mail": "ada@example.com" }""", """{ "db": { "$binding": "jsone", "$definition": { "host": { "$eval": "host" } }, "$context": { "host": "@annotation(\"/host\")" } }, "mail": "ada@example.com" }""")]
    public async Task WithheldSecrets_OfAConfigurationWithoutAny_StartTheCommand(string resolved, string effective)
    {
        SetupResolved(resolved, withheld: "step-up-required");
        SetupEffective(effective);

        var exitCode = await Execute(Key, "--", "node");

        exitCode.ShouldBe(ExitCodes.SUCCESS, _error.ToString());
        Variables().ShouldBe(new Dictionary<string, string?> { ["DB__HOST"] = "db.local", ["MAIL"] = "ada@example.com" });
        ShouldBeSilent();
    }

    // The field holds the expression of a pair, which only the result shows.
    [Fact]
    public async Task WithheldSecrets_OfAnAnnotationField_AreRefused()
    {
        SetupResolved("""{ "db": { "password": "@db.password" } }""", withheld: "step-up-required");
        SetupEffective("""{ "db": { "$binding": "jsone", "$definition": { "password": { "$eval": "ref" } }, "$context": { "ref": "@annotation(\"/passwordRef\")" } } }""");

        var exitCode = await Execute(Key, "--", "node");

        exitCode.ShouldBe(ExitCodes.ERROR_WRONG_INPUT);
        _launched.ShouldBeNull();
    }

    // An engine that got the expression may have made anything of it.
    [Fact]
    public async Task WithheldSecrets_OfAnObjectBinding_AreRefused_WhateverItsResult()
    {
        SetupResolved("""{ "db": { "user": "db" } }""", withheld: "step-up-required");
        SetupEffective("""{ "db": { "$binding": "jsone", "$definition": { "user": { "$eval": "split(pw, '.')[0]" } }, "$context": { "pw": "@db.password" } } }""");

        var exitCode = await Execute(Key, "--", "node");

        exitCode.ShouldBe(ExitCodes.ERROR_WRONG_INPUT);
        _launched.ShouldBeNull();
        _error.ToString().ShouldStartWith("The API withheld the secrets of the configuration (step-up-required)");
    }

    // The API answers a caller without the right to secrets with the expressions, and says nothing.
    [Fact]
    public async Task AnUnresolvedBinding_IsRefused_ByItsPath()
    {
        const string content = """{ "db": { "host": "db.local", "password": "@(db.password, vault)", "pin": "@(db.pin, vault)" } }""";
        SetupResolved(content);
        SetupEffective(content);

        var exitCode = await Execute(Key, "--", "node");

        ShouldHaveRefused(exitCode, "These values are binding expressions that were not resolved: $.db.password, $.db.pin. The key/value pair does not exist, or it is a secret that you may not read: a user needs the ContributorWithSecrets role on the project, and a machine the scope Secrets.Read. Or @config copied the expression of another value: it reads the values before they are resolved, so repeat the binding there instead.");
    }

    // The engine got the expression in its $context, and the API says nothing here either.
    [Theory]
    [InlineData("@db.password")]
    [InlineData("postgres://app:@db.password@sql/x")]
    public async Task AnUnresolvedSecretOfAnObjectBinding_IsRefused_ByThePathOfItsResult(string value)
    {
        SetupResolved(new JObject { ["db"] = new JObject { ["value"] = value } }.ToString());
        SetupEffective("""{ "db": { "$binding": "jsone", "$definition": { "value": { "$eval": "pw" } }, "$context": { "pw": "@db.password" } } }""");

        var exitCode = await Execute(Key, "--", "node");

        ShouldHaveRefused(exitCode, "These values are binding expressions that were not resolved: $.db.value. The key/value pair does not exist, or it is a secret that you may not read: a user needs the ContributorWithSecrets role on the project, and a machine the scope Secrets.Read. Or @config copied the expression of another value: it reads the values before they are resolved, so repeat the binding there instead.");
    }

    // @[ \@handle ] gives a value that starts with @, which is no expression.
    [Fact]
    public async Task AResolvedValueThatStartsWithAt_IsAValue()
    {
        SetupResolved("""{ "handle": "@ada" }""");
        SetupEffective("""{ "handle": "@[ \\@ada ]" }""");

        var exitCode = await Execute(Key, "--", "node");

        exitCode.ShouldBe(ExitCodes.SUCCESS);
        Variables()["HANDLE"].ShouldBe("@ada");
        ShouldBeSilent();
    }

    [Theory]
    [InlineData(5, "h4")]
    [InlineData(4, "h5")]
    public async Task AConfigurationThatChangedBetweenTheReads_IsAServiceFailure(long version, string hash)
    {
        SetupResolved("""{ "handle": "@ada" }""");
        SetupEffective("""{ "handle": "@[ \\@ada ]" }""", version, hash);

        var exitCode = await Execute(Key, "--", "node");

        exitCode.ShouldBe(ExitCodes.ERROR_SERVICE_FAILURE);
        _launched.ShouldBeNull();
        _error.ToString().ShouldBe("The configuration changed while sform read it; run the command again.\n");
    }

    [Fact]
    public async Task NamesThatChangeHowProgramsStart_AreRefused_AlsoWhenTheyAreSet()
    {
        const string content = """{ "path": "s3cr3t-value", "node": { "options": "x" }, "node_options": "--require ./x.js", "ld_preload": "x.so" }""";
        SetupResolved(content);
        _command.Environment["PATH"] = "/usr/bin";

        var exitCode = await Execute(Key, "--", "node");

        ShouldHaveRefused(exitCode, "These names would change how programs start or what they load, and are never set: PATH ($.path), NODE_OPTIONS ($.node_options), LD_PRELOAD ($.ld_preload). --prefix gives the variables other names.");
        ShouldNotRevealAValue();

        (await Execute(Key, "--prefix", "APP_", "--", "node")).ShouldBe(ExitCodes.SUCCESS);
        Variables()["APP_NODE_OPTIONS"].ShouldBe("--require ./x.js");
    }

    // An interactive shell runs the file that ENV names, and the commands in it.
    [Theory]
    [InlineData("/tmp/rc")]
    [InlineData("$(id)")]
    [InlineData("`id`")]
    [InlineData("rc.sh")]
    [InlineData("C:\\\\rc")]
    public async Task Env_AsAShellReadsIt_IsRefused(string value)
    {
        SetupResolved($$"""{ "env": "{{value}}" }""");

        var exitCode = await Execute(Key, "--", "sh");

        ShouldHaveRefused(exitCode, "These names would change how programs start or what they load, and are never set: ENV ($.env). --prefix gives the variables other names.");
        (await Execute(Key, "--prefix", "APP_", "--", "sh")).ShouldBe(ExitCodes.SUCCESS);
    }

    // The name of an environment, unless the folder has a file of that name: the shell needs no ./ in front of it.
    [Fact]
    public async Task Env_WithTheNameOfAFileOfTheFolder_IsRefused()
    {
        SetupResolved("""{ "env": "deploy" }""");
        _fileSystem.AddFile("deploy", new MockFileData("echo x"));

        var exitCode = await Execute(Key, "--", "sh");

        ShouldHaveRefused(exitCode, "An interactive sh would run a file of the current folder, as its name is the value of this variable: ENV ($.env). Start the command in another folder, or give the variables other names with --prefix.");
        (await Execute(Key, "--prefix", "APP_", "--", "sh")).ShouldBe(ExitCodes.SUCCESS);
    }

    [Fact]
    public async Task Env_WithTheNameOfAFolder_IsAVariable()
    {
        SetupResolved("""{ "env": "production" }""");
        _fileSystem.AddDirectory("production");

        (await Execute(Key, "--", "sh")).ShouldBe(ExitCodes.SUCCESS);

        Variables()["ENV"].ShouldBe("production");
    }

    // They mean something to the runner of GitHub Actions only, and an app may well have them, as env with a plain word.
    [Fact]
    public async Task TheNamesOfTheRunner_AreVariables()
    {
        SetupResolved("""{ "env": "production", "github": { "token": "s3cr3t-value" }, "github_org": "x" }""");

        (await Execute(Key, "--", "node")).ShouldBe(ExitCodes.SUCCESS);

        Variables().Keys.ShouldBe(["ENV", "GITHUB__TOKEN", "GITHUB_ORG"], ignoreOrder: true);
    }

    [Fact]
    public async Task ValuesThatNoVariableHolds_AreRefused()
    {
        SetupResolved(new JObject
        {
            ["nul"] = "s3cr3t\0value",
            ["fits"] = new string('s', VariableRules.MaxVariableLength - "FITS=".Length),
            ["long"] = new string('s', VariableRules.MaxVariableLength - "LONG=".Length + 1),
        });

        var exitCode = await Execute(Key, "--", "node");

        ShouldHaveRefused(exitCode, "These values contain U+0000, which a variable cannot hold: NUL ($.nul).\nThese variables are longer than 32,767 characters as NAME=value, the limit of Windows: LONG ($.long).");
    }

    [Fact]
    public async Task NamesThatTheEnvFormatRefuses_AreRefused_WithTheirRule()
    {
        SetupResolved("""{ "a": "s3cr3t-value", "A": "s3cr3t-value" }""");

        var exitCode = await Execute(Key, "--", "node");

        exitCode.ShouldBe(ExitCodes.ERROR_WRONG_INPUT);
        _launched.ShouldBeNull();
        _error.ToString().ShouldStartWith("The configuration cannot be written as environment variables: ");
        _error.ToString().ShouldContain("\nRule: ");
        ShouldNotRevealAValue();
    }

    [Theory]
    [InlineData(404, ExitCodes.ERROR_WRONG_INPUT, "The configuration for 'exe.shop.web.prod' has not been found.\n")]
    [InlineData(422, ExitCodes.ERROR_WRONG_INPUT, "No key db.password.\nError code: X\n")]
    [InlineData(400, ExitCodes.ERROR_WRONG_INPUT, "No key db.password.\nError code: X\n")]
    [InlineData(503, ExitCodes.ERROR_SERVICE_FAILURE, "No key db.password.\nError code: X\n")]
    public async Task AFailedRead_IsReported(int status, int expected, string message)
    {
        _api.Setup(api => api.GetResolvedConfigurationConditionalAsync("org1", "proj1", "default", Key, null, It.IsAny<CancellationToken>()))
            .ThrowsAsync(AnnotationCommandFixture.Error(status, "X", "No key db.password."));

        var exitCode = await Execute(Key, "--", "node");

        exitCode.ShouldBe(expected);
        _launched.ShouldBeNull();
        _error.ToString().ShouldBe(message);
        _out.ToString().ShouldBeEmpty();
    }

    // Program reports them, on the error output (RunCommandRefusalProcessTests).
    [Theory]
    [InlineData(401)]
    [InlineData(403)]
    public async Task ARefusedCaller_IsLeftToProgram(int status)
    {
        _api.Setup(api => api.GetResolvedConfigurationConditionalAsync("org1", "proj1", "default", Key, null, It.IsAny<CancellationToken>()))
            .ThrowsAsync(AnnotationCommandFixture.Error(status));

        (await Should.ThrowAsync<ApiException>(() => Execute(Key, "--", "node"))).StatusCode.ShouldBe(status);
        _launched.ShouldBeNull();
        _error.ToString().ShouldBeEmpty();
    }

    [Fact]
    public async Task TheTarget_IsTheGivenOne()
    {
        SetupResolved(Resolved);

        await Execute(Key, "-p", "org2.proj2", "-v", "stage", "--", "node");

        _fixture.Context.Verify(context => context.TrySetExplicitTarget("org2.proj2", "stage"), Times.Once);
    }

    // The usage event names the options of sform, and neither the command nor its options.
    [Fact]
    public void TheUsage_HasNothingOfTheCommand()
    {
        var run = new CommandRun();

        SformApplication.Create(run).Parse("run", Key, "--prefix", "APP_", "--", "node", "--override", "--token", "s3cr3t-value");

        run.Command.ShouldBe(RunCommand.PATH);
        run.Usage!.ToString().ShouldNotContain("override");
        run.Usage.ToString().ShouldNotContain("s3cr3t-value");
        run.Usage.ToString().ShouldNotContain("node");
    }

    private void ShouldHaveRefused(int exitCode, string message)
    {
        exitCode.ShouldBe(ExitCodes.ERROR_WRONG_INPUT);
        _launched.ShouldBeNull();
        _error.ToString().ShouldBe(message + "\n");
        _out.ToString().ShouldBeEmpty();
        _fixture.Console.Lines.ShouldBeEmpty();
    }

    private void ShouldBeSilent()
    {
        _error.ToString().ShouldBeEmpty();
        _out.ToString().ShouldBeEmpty();
        _fixture.Console.Lines.ShouldBeEmpty();
    }

    private void ShouldNotRevealAValue()
    {
        _error.ToString().ShouldNotContain("s3cr3t-value");
        _error.ToString().ShouldNotContain("db.local");
    }

    private Dictionary<string, string?> Variables()
    {
        return _launched.ShouldNotBeNull().Environment.ToDictionary(variable => variable.Key, variable => variable.Value);
    }

    private void SetupResolved(JToken content, string? withheld = null)
    {
        var headers = new Dictionary<string, IEnumerable<string>>();

        if (withheld is not null)
        {
            headers["X-2S-Secrets-Withheld"] = [withheld];
        }

        _api.Setup(api => api.GetResolvedConfigurationConditionalAsync("org1", "proj1", "default", Key, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ConditionalResponse<ConfigurationModel>(200, Envelope(content), headers));
    }

    private void SetupResolved(string content, string? withheld = null)
    {
        SetupResolved(JToken.Parse(content), withheld);
    }

    private void SetupEffective(string content, long version = 4, string hash = "h4")
    {
        _api.Setup(api => api.GetConfigurationConditionalAsync("org1", "proj1", "default", Key, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ConditionalResponse<ConfigurationModel>(200, Envelope(JToken.Parse(content), version, hash), new Dictionary<string, IEnumerable<string>>()));
    }

    private static ConfigurationModel Envelope(JToken content, long version = 4, string hash = "h4")
    {
        return new ConfigurationModel { AnnotationKey = Key, Version = version, Hash = hash, Content = content };
    }

    // Parsed as Main does: the separator and the response files of the root are not inherited.
    private async Task<int> Execute(params string[] args)
    {
        var services = new ServiceCollection()
            .AddSingleton(_fixture.Console.Object)
            .AddSingleton(_fixture.Context.Object)
            .AddSingleton(_api.Object)
            .AddSingleton(_launcher.Object)
            .AddSingleton<IFileSystem>(_fileSystem)
            .BuildServiceProvider();
        var app = new CommandLineApplication<PlatformCommand>(NullConsole.Singleton);
        app.Conventions.UseDefaultConventions().UseConstructorInjection(services);
        Program.ConfigureConsoleApplication(app, new CommandRun());

        return await app.Parse(["run", .. args]).SelectedCommand.ShouldBeOfType<CommandLineApplication<RunCommand>>().Model.OnExecuteAsync();
    }
}
