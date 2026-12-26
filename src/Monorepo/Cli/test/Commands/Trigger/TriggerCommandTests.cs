using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;
using _42.CLI.Toolkit.Output;
using _42.Monorepo.Cli.Commands.Trigger;
using _42.Monorepo.Cli.Model.Items;
using _42.Monorepo.Cli.Model.Records;
using _42.Monorepo.Cli.Scripting;
using _42.Monorepo.Cli.Triggers;
using _42.Monorepo.Cli.Triggers.Output;
using _42.Monorepo.Cli.Triggers.Planning;
using _42.Monorepo.Cli.Triggers.Ranges;
using _42.Monorepo.Cli.UnitTests.Triggers.Testing;
using McMaster.Extensions.CommandLineUtils;
using Moq;
using Shouldly;
using Xunit;

namespace _42.Monorepo.Cli.UnitTests.Commands.Trigger;

/// <summary>
/// The exit codes of the commands, which are all that a CI job sees.
/// </summary>
public class TriggerCommandTests
{
    private const string PLAN_FILE = "/plan/plan.json";

    private readonly Mock<ITriggerPlanService> _planService = new();
    private readonly Mock<IScriptingService> _scripting = new();
    private readonly Mock<ICommandContext> _context = new();
    private readonly MockFileSystem _fileSystem = new();
    private readonly Dictionary<string, string> _variables = [];
    private readonly StringWriter _output = new();
    private readonly StringWriter _error = new();

    [Theory]
    [InlineData(TriggerKind.PullRequest, false, true, ExitCodes.ERROR_WRONG_INPUT)]
    [InlineData(TriggerKind.PullRequest, false, false, ExitCodes.SUCCESS)]
    [InlineData(TriggerKind.Push, false, true, ExitCodes.SUCCESS)]
    [InlineData(TriggerKind.Push, true, true, ExitCodes.ERROR_WRONG_INPUT)]
    [InlineData(TriggerKind.Push, true, false, ExitCodes.SUCCESS)]
    public async Task Plan_FailsForAProblemThatCanStillBeFixed(TriggerKind kind, bool isLocal, bool hasProblem, int expected)
    {
        SetPlan(CreatePlan(kind, isLocal, hasProblem));

        (await CreatePlanCommand().OnExecuteAsync()).ShouldBe(expected);
    }

    [Fact]
    public async Task Plan_WritesItsFilesAlsoWithAProblem()
    {
        SetPlan(CreatePlan(TriggerKind.PullRequest, hasProblem: true));
        var command = CreatePlanCommand();
        command.JsonFile = PLAN_FILE;
        command.MarkdownFile = "/plan/plan.md";

        await command.OnExecuteAsync();

        TriggerPlanSerializer.Deserialize(_fileSystem.File.ReadAllText(PLAN_FILE)).Problems.Count.ShouldBe(1);
        _fileSystem.File.ReadAllText("/plan/plan.md").ShouldContain("### Problems");
    }

    [Fact]
    public async Task Plan_IntoTheRootOfADrive_IsAnInputError()
    {
        // The real file system, because the one in the memory fails in another way. No file can have this path.
        SetPlan(CreatePlan(TriggerKind.Push));
        var command = new TriggerPlanCommand(CreateConsole(), _context.Object, _planService.Object, CreateEnvironment(), new FileSystem()) { JsonFile = "/" };

        (await command.OnExecuteAsync()).ShouldBe(ExitCodes.ERROR_WRONG_INPUT);
        _error.ToString().ShouldContain("'/' cannot be written");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Plan_NamesEveryMistakeOfTheConfiguration(bool isGitHub)
    {
        _planService
            .Setup(service => service.CreatePlan(It.IsAny<TriggerContextSource>(), It.IsAny<string?>()))
            .Throws(new TriggerException(["first", "second"]));

        if (isGitHub)
        {
            _variables["GITHUB_ACTIONS"] = "true";
        }

        (await CreatePlanCommand().OnExecuteAsync()).ShouldBe(ExitCodes.ERROR_WRONG_INPUT);

        // GitHub reads its annotations from the standard output.
        var text = (isGitHub ? _output : _error).ToString().ReplaceLineEndings("\n");
        text.ShouldBe(isGitHub ? "::error::first\n::error::second\n" : "Error: first\nError: second\n");
    }

    [Fact]
    public async Task Run_ReturnsTheExitCodeOfTheScript()
    {
        IScriptContext? executed = null;
        SetItem("src/A");
        SetPlanFile(CreatePlan(TriggerKind.Push));
        _scripting.Setup(service => service.FindScript(It.IsAny<IItem>(), "test")).Returns("do it");
        _scripting
            .Setup(service => service.ExecuteScriptAsync(It.IsAny<IScriptContext>(), It.IsAny<CancellationToken>()))
            .Callback((IScriptContext context, CancellationToken _) => executed = context)
            .ReturnsAsync(7);

        (await CreateRunCommand("verify", "./src/A/").OnExecuteAsync()).ShouldBe(7);

        executed.ShouldNotBeNull().Script.ShouldBe("do it");
        executed.Environment["MREPO_EVENT"].ShouldBe("verify");
        executed.Environment["MREPO_AFFECTED"].ShouldBe("src/A/App");
        executed.Environment["MREPO_SECRETS"].ShouldBeNull();
        _context.Verify(context => context.ReInitialize("src/A"), Times.Once);
    }

    [Theory]
    [InlineData("deploy", "src/A", "The plan does not start the event 'deploy' for 'src/A'.")]
    [InlineData("verify", "src/A/App", "The plan does not start the event 'verify' for 'src/A/App'.")]
    [InlineData(null, "src/A", "The event and the item are missing")]
    [InlineData("verify", "src/A", "There is no script 'test' for 'src/A'.")]
    public async Task Run_RefusesWhatIsNotPlannedOrHasNoScript(string? eventName, string item, string expected)
    {
        SetItem("src/A");
        SetPlanFile(CreatePlan(TriggerKind.Push));
        _scripting.Setup(service => service.FindScript(It.IsAny<IItem>(), It.IsAny<string>())).Returns(" ");

        (await CreateRunCommand(eventName, item).OnExecuteAsync()).ShouldBe(ExitCodes.ERROR_WRONG_INPUT);

        _error.ToString().ShouldContain(expected);
        VerifyNothingRan();
    }

    [Fact]
    public async Task Run_RefusesAPlanOfAnotherCommit()
    {
        SetItem("src/A");
        SetPlanFile(CreatePlan(TriggerKind.Push));
        _planService.Setup(service => service.EnsureCurrent(It.IsAny<TriggerPlan>())).Throws(new TriggerException("another commit"));

        (await CreateRunCommand("verify", "src/A").OnExecuteAsync()).ShouldBe(ExitCodes.ERROR_WRONG_INPUT);
        VerifyNothingRan();
    }

    [Theory]
    [InlineData("HEAD~1", TriggerContextSource.Auto)]
    [InlineData(null, TriggerContextSource.GitHub)]
    public async Task Run_RefusesCommitsForAPlanThatHasThem(string? baseRevision, TriggerContextSource source)
    {
        SetItem("src/A");
        SetPlanFile(CreatePlan(TriggerKind.Push));
        _scripting.Setup(service => service.FindScript(It.IsAny<IItem>(), It.IsAny<string>())).Returns("do it");
        var command = CreateRunCommand("verify", "src/A");
        command.BaseRevision = baseRevision;
        command.ContextSource = source;

        (await command.OnExecuteAsync()).ShouldBe(ExitCodes.ERROR_WRONG_INPUT);

        _error.ToString().ShouldContain("--base and --context");
        VerifyNothingRan();
    }

    [Fact]
    public async Task Run_WithoutTheFileOfThePlan_IsAnInputError()
    {
        (await CreateRunCommand("verify", "src/A").OnExecuteAsync()).ShouldBe(ExitCodes.ERROR_WRONG_INPUT);
        _error.ToString().ShouldContain("cannot be read");
    }

    private static TriggerPlan CreatePlan(TriggerKind kind, bool isLocal = false, bool hasProblem = false)
    {
        var scenario = new PlanScenario(
            """
            {
              "triggers": { "events": { "verify": { "stage": 1, "on": [{ "pullRequest": {} }, { "push": {} }] } } },
              "items": [{ "path": "src/A", "events": { "verify": { "script": "test" } } }]
            }
            """)
            .WithFile("src/A/App/App.csproj", Projects.Referencing())
            .WithCommit($"fix: x{(hasProblem ? "\n\nMrepo-Trigger: nothing src/A" : string.Empty)}", "src/A/App/App.cs");

        scenario.Context = (kind is TriggerKind.Push ? PlanScenario.Push("main") : PlanScenario.PullRequest("feat/a", "main")) with { IsLocal = isLocal };
        return scenario.CreatePlan();
    }

    private void SetPlan(TriggerPlan plan)
    {
        _planService.Setup(service => service.CreatePlan(It.IsAny<TriggerContextSource>(), It.IsAny<string?>())).Returns(plan);
    }

    private void SetPlanFile(TriggerPlan plan)
    {
        _fileSystem.AddFile(PLAN_FILE, new MockFileData(TriggerPlanSerializer.Serialize(plan)));
    }

    private void SetItem(string path)
    {
        var repository = new RepositoryRecord(MonorepoDirectoryFunctions.GetMonorepoRootDirectory());
        var record = new WorksteadRecord(Path.Combine(repository.Path, path), repository);
        _context.SetupGet(context => context.Item).Returns(Mock.Of<IItem>(item => item.Record == record));
    }

    private void VerifyNothingRan()
    {
        _scripting.Verify(service => service.ExecuteScriptAsync(It.IsAny<IScriptContext>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    private TriggerPlanCommand CreatePlanCommand()
    {
        return new TriggerPlanCommand(CreateConsole(), _context.Object, _planService.Object, CreateEnvironment(), _fileSystem);
    }

    private TriggerRunCommand CreateRunCommand(string? eventName, string item)
    {
        return new TriggerRunCommand(CreateConsole(), _context.Object, _planService.Object, CreateEnvironment(), _fileSystem, _scripting.Object)
        {
            EventName = eventName,
            ItemPath = item,
            PlanFile = PLAN_FILE,
        };
    }

    private IExtendedConsole CreateConsole()
    {
        var console = Mock.Of<IConsole>(c => c.Out == _output && c.Error == _error);
        return Mock.Of<IExtendedConsole>(c => c.Console == console);
    }

    private IProcessEnvironment CreateEnvironment()
    {
        var environment = new Mock<IProcessEnvironment>();
        environment.Setup(e => e.GetVariable(It.IsAny<string>())).Returns((string name) => _variables.GetValueOrDefault(name));
        return environment.Object;
    }
}
