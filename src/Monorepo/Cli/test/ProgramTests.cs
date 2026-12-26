using System.Diagnostics;
using _42.Monorepo.Cli.UnitTests.Triggers.Testing;
using Shouldly;
using Xunit;

namespace _42.Monorepo.Cli.UnitTests;

/// <summary>
/// Starts the real tool, because it reads <c>mrepo.json</c> before any command runs.
/// </summary>
public sealed class ProgramTests : IDisposable
{
    private readonly GitSandbox _git = new();

    public void Dispose()
    {
        _git.Dispose();
    }

    [Theory]
    [InlineData("""{ "items": [ }""", "Could not parse the JSON file.")]
    [InlineData("""{ "items": [{ "path": "src/A" }, { "path": "src/A/" }] }""", "mrepo.json: the item 'src/A' is defined twice.")]
    [InlineData("""{ "items": [{ "path": "src/A" }, { "path": null }] }""", "mrepo.json: items[1].path: is missing")]
    [InlineData("""{ "items": {} }""", "Error: mrepo.json: items: expected an array, found an object")]
    public async Task AMistakeInTheConfiguration_IsAnInputError(string configuration, string expected)
    {
        _git.Commit("first", ("mrepo.json", configuration));

        var (exitCode, error) = await RunAsync("trigger", "plan");

        error.ReplaceLineEndings("\n").Split('\n').ShouldContain(expected);
        exitCode.ShouldBe(ExitCodes.ERROR_WRONG_INPUT);
    }

    [Fact]
    public async Task AValidConfiguration_GivesAPlan()
    {
        _git.Commit("first", ("mrepo.json", "{}"));

        var (exitCode, error) = await RunAsync("trigger", "plan");

        error.ShouldBeEmpty();
        exitCode.ShouldBe(ExitCodes.SUCCESS);
    }

    private async Task<(int ExitCode, string Error)> RunAsync(params string[] arguments)
    {
        var startInfo = new ProcessStartInfo("dotnet", [Path.Combine(AppContext.BaseDirectory, "42.Monorepo.Cli.dll"), .. arguments])
        {
            WorkingDirectory = _git.Path,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };

        // The tests can run in a job of GitHub Actions, and this repository is not the one of the job.
        startInfo.Environment.Remove("GITHUB_ACTIONS");

        using var process = Process.Start(startInfo).ShouldNotBeNull();
        var output = process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        var error = await process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
        await output;
        await process.WaitForExitAsync(TestContext.Current.CancellationToken);
        return (process.ExitCode, error);
    }
}
