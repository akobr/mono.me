using _42.Monorepo.Cli.UnitTests.Testing;
using Shouldly;
using Xunit;

namespace _42.Monorepo.Cli.UnitTests.Commands.Release;

/// <summary>
/// Releases with the built tool as a pipeline starts it: its exit codes, and what goes to which output.
/// </summary>
public class ReleaseProcessTests
{
    [Fact]
    public async Task AReleaseAndTheNextRun()
    {
        using var scenario = ReleaseScenario.CreateReleased("feat: a");
        var folder = Path.Combine(scenario.Git.Path, "src", "Shop");

        var (exitCode, output, error) = await ToolProcess.RunAsync(folder, "release", "--yes");

        error.ShouldBeEmpty();
        output.ShouldStartWith("Release of workstead Shop");
        output.ShouldContain("Released Shop/v.1.1.0 at commit ");
        exitCode.ShouldBe(0);
        scenario.Git.Remote.Tags["Shop/v.1.1.0"].Target.Sha.ShouldBe(scenario.Git.Remote.Branches["main"].Tip.Sha);

        (exitCode, output, error) = await ToolProcess.RunAsync(folder, "release", "--yes");

        error.ShouldBeEmpty();
        output.ShouldStartWith("Nothing to release");
        ((byte)exitCode).ShouldBe((byte)42);

        (exitCode, output, error) = await ToolProcess.RunAsync(folder, "release", "tag", "--yes");

        error.ShouldBeEmpty();
        output.ShouldStartWith("Nothing to tag");
        ((byte)exitCode).ShouldBe((byte)42);
    }

    [Fact]
    public async Task AFailure_IsOnTheErrorOutput()
    {
        using var scenario = ReleaseScenario.CreateReleased("something");
        var folder = Path.Combine(scenario.Git.Path, "src", "Shop");
        var before = scenario.Git.Describe();

        var (exitCode, output, error) = await ToolProcess.RunAsync(folder, "release", "--yes");

        output.ShouldBeEmpty();
        error.ShouldStartWith("Error: All changes of 'src/Shop' since 1.0.0 are unknown (1)");
        exitCode.ShouldBe(2);

        (exitCode, output, error) = await ToolProcess.RunAsync(folder, "release");

        output.ShouldBeEmpty();
        error.ShouldStartWith("Error: This command asks questions, and there is no terminal. Add --yes");
        exitCode.ShouldBe(2);

        (exitCode, _, error) = await ToolProcess.RunAsync(scenario.Git.Path, "release", "--yes");

        error.ShouldStartWith("Error: Only a workstead or a project can be released without questions.");
        exitCode.ShouldBe(3);
        scenario.Git.Describe().ShouldBe(before);
    }

    /// <summary>
    /// The option of the release has the same name.
    /// </summary>
    [Fact]
    public async Task TheVersionOfTheTool_IsStillThere()
    {
        using var scenario = ReleaseScenario.CreateReleased();

        var (exitCode, output, _) = await ToolProcess.RunAsync(scenario.Git.Path, "--version");

        output.ShouldMatch(@"\d+\.\d+\.\d+");
        exitCode.ShouldBe(0);
    }
}
