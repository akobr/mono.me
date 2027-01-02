using System.Diagnostics;
using System.IO.Abstractions;
using _42.Monorepo.Cli.Processes;
using _42.Monorepo.Cli.Triggers;
using _42.Monorepo.Cli.UnitTests.Testing;
using Microsoft.Extensions.Hosting;
using Moq;
using Shouldly;
using Xunit;

namespace _42.Monorepo.Cli.UnitTests.Processes;

public class ProcessRunnerTests
{
    private static readonly Dictionary<string, string> _noVariables = [];

    private readonly ProcessRunner _runner = ProcessRunners.Create();

    [Fact]
    public async Task ItReturnsTheOutputAndTheExitCode()
    {
        var folder = Path.GetTempPath();

        var version = await _runner.RunAsync("git", ["--version"], folder, _noVariables);
        var failure = await _runner.RunAsync("git", ["no-such-command"], folder, _noVariables);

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

        (await _runner.RunAsync("git", ["config", "demo.name"], Path.GetTempPath(), variables)).Output.ShouldBe("žluťoučký \"kůň\"\n");
        (await _runner.RunAsync("git", ["-c", "demo.name=a \"b\" c", "config", "demo.name"], Path.GetTempPath(), _noVariables)).Output.ShouldBe("a \"b\" c\n");
        (await _runner.RunAsync("git", ["hash-object", "--stdin"], Path.GetTempPath(), _noVariables)).Output.ShouldBe("e69de29bb2d1d6434b8b29ae775ad8c2e48c5391\n");
    }

    [Fact]
    public async Task AProgramThatIsNotInstalled_HasItsOwnException()
    {
        var exception = await Should.ThrowAsync<ProcessNotFoundException>(
            () => _runner.RunAsync("no-such-program-42", [], Path.GetTempPath(), _noVariables));

        exception.Program.ShouldBe("no-such-program-42");
        exception.Message.ShouldContain("no-such-program-42");
    }

    /// <summary>
    /// The current folder is in the repository, so a file there could be anything.
    /// </summary>
    [Theory]
    [InlineData("")]
    [InlineData(".")]
    [InlineData("tools")]
    public async Task AProgramInTheCurrentFolder_IsNotStarted(string folder)
    {
        var fileSystem = new Mock<IFileSystem>();
        fileSystem.Setup(system => system.Path).Returns(new FileSystem().Path);
        fileSystem.Setup(system => system.File.Exists(It.IsAny<string>())).Returns(true);
        var environment = Mock.Of<IProcessEnvironment>(variables => variables.GetVariable("PATH") == $"{folder}{Path.PathSeparator}{folder}");
        var runner = new ProcessRunner(fileSystem.Object, environment, Mock.Of<IHostApplicationLifetime>());

        var exception = await Should.ThrowAsync<ProcessNotFoundException>(() => runner.RunAsync("git", [], Path.GetTempPath(), _noVariables));

        exception.Message.ShouldEndWith("no folder of the variable PATH has it.");
    }

    /// <summary>
    /// Ctrl+C and SIGTERM can go to all processes at once, and then the program is often the first one that ends.
    /// </summary>
    [Theory]
    [InlineData(130)]
    [InlineData(143)]
    public async Task AProgramThatWasStoppedItself_IsNoFailure(int exitCode)
    {
        await Should.ThrowAsync<OperationCanceledException>(
            () => _runner.RunAsync("git", ["-c", $"alias.stop=!exit {exitCode}", "stop"], Path.GetTempPath(), _noVariables));
    }

    /// <summary>
    /// Also what the program has started itself is stopped.
    /// </summary>
    [Fact]
    public async Task AStop_EndsTheProgram()
    {
        using var stopping = new CancellationTokenSource();
        var runner = ProcessRunners.Create(stopping.Token);
        var time = Stopwatch.StartNew();
        stopping.CancelAfter(TimeSpan.FromSeconds(1));

        await Should.ThrowAsync<OperationCanceledException>(
            () => runner.RunAsync("git", ["-c", "alias.wait=!sleep 30", "wait"], Path.GetTempPath(), _noVariables));

        time.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(20));
        await Should.ThrowAsync<OperationCanceledException>(() => runner.RunAsync("git", ["--version"], Path.GetTempPath(), _noVariables));
    }
}
