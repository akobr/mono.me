using _42.Monorepo.Cli.Processes;
using Shouldly;
using Xunit;

namespace _42.Monorepo.Cli.UnitTests.Processes;

public class ProcessRunnerTests
{
    private static readonly Dictionary<string, string> _noVariables = [];

    [Fact]
    public async Task ItReturnsTheOutputAndTheExitCode()
    {
        var folder = Path.GetTempPath();

        var version = await new ProcessRunner().RunAsync("git", ["--version"], folder, _noVariables);
        var failure = await new ProcessRunner().RunAsync("git", ["no-such-command"], folder, _noVariables);

        version.IsSuccess.ShouldBeTrue();
        version.Output.ShouldStartWith("git version");
        failure.IsSuccess.ShouldBeFalse();
        failure.Error.ShouldContain("no-such-command");
    }

    /// <summary>
    /// Also an argument with quotes and spaces gets there, and a program that reads an input does not wait for it.
    /// </summary>
    [Fact]
    public async Task ItPassesTheArgumentsAndTheVariables()
    {
        var variables = new Dictionary<string, string>
        {
            ["GIT_CONFIG_COUNT"] = "1",
            ["GIT_CONFIG_KEY_0"] = "demo.name",
            ["GIT_CONFIG_VALUE_0"] = "žluťoučký \"kůň\"",
        };

        var runner = new ProcessRunner();

        (await runner.RunAsync("git", ["config", "demo.name"], Path.GetTempPath(), variables)).Output.ShouldBe("žluťoučký \"kůň\"\n");
        (await runner.RunAsync("git", ["-c", "demo.name=a \"b\" c", "config", "demo.name"], Path.GetTempPath(), _noVariables)).Output.ShouldBe("a \"b\" c\n");
        (await runner.RunAsync("git", ["hash-object", "--stdin"], Path.GetTempPath(), _noVariables)).Output.ShouldBe("e69de29bb2d1d6434b8b29ae775ad8c2e48c5391\n");
    }

    [Fact]
    public async Task AProgramThatIsNotInstalled_HasItsOwnException()
    {
        var exception = await Should.ThrowAsync<ProcessNotFoundException>(
            () => new ProcessRunner().RunAsync("no-such-program-42", [], Path.GetTempPath(), _noVariables));

        exception.Program.ShouldBe("no-such-program-42");
        exception.Message.ShouldContain("no-such-program-42");
    }
}
