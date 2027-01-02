using _42.Monorepo.Cli.UnitTests.Testing;
using Shouldly;
using Xunit;
using static _42.Monorepo.Cli.UnitTests.Testing.ScriptedConsole;

namespace _42.Monorepo.Cli.UnitTests.Commands.Release;

/// <summary>
/// The options of the release, and what is left of the questions with them.
/// </summary>
[Collection(nameof(MrepoToolCollection))]
public class ReleaseCommandOptionsTests
{
    private static readonly (string Question, string Answer)[] _releaseIt =
    [
        ("Please pick what to do next", "release it!"),
        ("Should I automatically prepare a commit", ENTER),
    ];

    [Theory]
    [InlineData("--publish", "pr")]
    [InlineData("--remote", "upstream")]
    public async Task WithQuestions_TheAnswersOfAPipelineAreRefused(params string[] arguments)
    {
        using var scenario = ReleaseScenario.CreateReleased("fix: a");
        var console = new ScriptedConsole();

        (await MrepoTool.RunAsync(scenario.Git, ReleaseScenario.SHOP, console, ["release", .. arguments])).ShouldBe(ExitCodes.ERROR_WRONG_INPUT);

        console.Errors.ShouldContain("--publish and --remote are only for a release without questions. Add --yes");
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task WithQuestions_WithoutATerminal_StopsBeforeTheFirstOne(bool isInputRedirected, bool isOutputRedirected)
    {
        using var scenario = ReleaseScenario.CreateReleased("fix: a");
        var before = scenario.Git.Describe();
        var console = CreateWithoutTerminal(isInputRedirected, isOutputRedirected);

        (await MrepoTool.RunAsync(scenario.Git, ReleaseScenario.SHOP, console, "release")).ShouldBe(ExitCodes.ERROR_WRONG_INPUT);

        console.Errors.ShouldBe("Error: This command asks questions, and there is no terminal. Add --yes to release without them, or --dry-run to see what would happen.\n");
        console.Output.ShouldBeEmpty();
        scenario.Git.Describe().ShouldBe(before);
    }

    [Theory]
    [InlineData("next")]
    [InlineData("1")]
    [InlineData("v.1.0.0")]
    [InlineData("")]
    public async Task AVersionThatIsNone_IsRefused(string version)
    {
        using var scenario = ReleaseScenario.CreateReleased("fix: a");

        await scenario.ShouldStopAsync(ExitCodes.ERROR_WRONG_INPUT, $"'{version}' is not a version. Use a format such as", "release", "--yes", "--version", version);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("7")]
    [InlineData("push,pr")]
    [InlineData("nowhere")]
    [InlineData("")]
    public async Task AnotherValueOfPublish_IsRefused(string publishing)
    {
        using var scenario = ReleaseScenario.CreateReleased("fix: a");

        await scenario.ShouldStopAsync(ExitCodes.ERROR_WRONG_INPUT, $"'{publishing}' is not a value of --publish. Use push, pr or branch.", "release", "--yes", "--publish", publishing);
    }

    [Theory]
    [InlineData("branch")]
    [InlineData("Branch")]
    public async Task AValueOfPublish_CanBeInAnyCase(string publishing)
    {
        using var scenario = ReleaseScenario.CreateReleased("fix: a");

        (await scenario.RunAsync("release", "--dry-run", "--publish", publishing)).ShouldBe(ExitCodes.SUCCESS);

        scenario.Output.ShouldContain("Publish:       create the local branch release/Shop/v.1.0.1\n");
    }

    [Theory]
    [InlineData("fix: a")]
    [InlineData("docs: a")]
    [InlineData("something")]
    [InlineData]
    public async Task Version_AnswersTheQuestionsAboutTheVersion(params string[] changes)
    {
        using var scenario = ReleaseScenario.CreateReleased(changes);
        var console = new ScriptedConsole(_releaseIt);

        (await MrepoTool.RunAsync(scenario.Git, ReleaseScenario.SHOP, console, "release", "--version", "1.7.0")).ShouldBe(ExitCodes.SUCCESS);

        scenario.Git.Repository.Head.FriendlyName.ShouldBe("release/Shop/v.1.7.0");
        scenario.Git.Read(ReleaseScenario.VERSION_FILE).ShouldContain("1.7.0");
    }

    [Fact]
    public async Task Version_IsTheFirstOneToo()
    {
        using var scenario = new ReleaseScenario();
        var console = new ScriptedConsole(_releaseIt);

        (await MrepoTool.RunAsync(scenario.Git, ReleaseScenario.SHOP, console, "release", "--version", "1.0.0")).ShouldBe(ExitCodes.SUCCESS);

        scenario.Git.Repository.Head.FriendlyName.ShouldBe("release/Shop/v.1.0.0");
    }

    /// <summary>
    /// The menu still offers another version.
    /// </summary>
    [Fact]
    public async Task Version_CanBeChangedInTheMenu()
    {
        using var scenario = ReleaseScenario.CreateReleased("fix: a");
        var console = new ScriptedConsole([("Please pick what to do next", "change version"), ("Please provide new version", "1.8.0"), .. _releaseIt]);

        (await MrepoTool.RunAsync(scenario.Git, ReleaseScenario.SHOP, console, "release", "--version", "1.7.0")).ShouldBe(ExitCodes.SUCCESS);

        scenario.Git.Repository.Head.FriendlyName.ShouldBe("release/Shop/v.1.8.0");
    }
}
