using System.Diagnostics;
using System.Text.RegularExpressions;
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

    [Theory]
    [InlineData("{ broken")]
    [InlineData(null)]
    public async Task TheHistoryDoesNotReadTheWorkingTree(string? configuration)
    {
        // Inside of another mono-repository, whose mrepo.json is the next one on the way up.
        using var outer = new GitSandbox();
        outer.Commit("outer", ("mrepo.json", "{}"), (".gitignore", ".worktrees/"));
        var path = Path.Combine(outer.Path, ".worktrees", "topic");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        outer.Repository.Worktrees.Add("topic", path, isLocked: false);
        Directory.CreateDirectory(Path.Combine(path, "src"));
        outer.Commit("only outside", ("a.txt", "1"));
        var file = Path.Combine(path, "mrepo.json");

        if (configuration is null)
        {
            File.Delete(file);
        }
        else
        {
            File.WriteAllText(file, configuration);
        }

        var (exitCode, output, error) = await RunInAsync(Path.Combine(path, "src"), "trigger", "history", "HEAD~0..main");

        error.ShouldBeEmpty();
        output.ShouldContain("only outside");
        exitCode.ShouldBe(ExitCodes.SUCCESS);

        // The parser takes the names of the commands in any case.
        (_, output, _) = await RunInAsync(Path.Combine(path, "src"), "Trigger", "History", "HEAD..HEAD", "--as", "pull-request");
        output.ShouldStartWith("Replayed as pull requests from 'topic' to 'main'");
    }

    [Theory]
    [InlineData("trigger\nhistory\nHEAD~1..HEAD\n")]
    [InlineData("# what the last commit starts\nTrigger\nHistory\n", "HEAD~1..HEAD")]
    [InlineData("trigger\n", "history", "@~1..@")]
    public async Task TheCommandCanComeFromAFile(string text, params string[] others)
    {
        _git.Commit("first", ("mrepo.json", "{}"));
        _git.Commit("second", ("a.txt", "1"));
        File.WriteAllText(Path.Combine(_git.Path, "mrepo.json"), "{ broken");
        File.WriteAllText(Path.Combine(_git.Path, "history.rsp"), text);

        var (exitCode, output, error) = await RunInAsync(_git.Path, ["@history.rsp", .. others]);

        error.ShouldBeEmpty();
        output.ShouldContain("second");
        exitCode.ShouldBe(ExitCodes.SUCCESS);
    }

    [Fact]
    public async Task AFileWithAnotherCommandReadsTheWorkingTree()
    {
        _git.Commit("first", ("mrepo.json", "{ broken"));
        File.WriteAllText(Path.Combine(_git.Path, "plan.rsp"), "trigger\nplan\n");

        var (exitCode, error) = await RunAsync("@plan.rsp");

        error.ShouldContain("Could not parse the JSON file.");
        exitCode.ShouldBe(ExitCodes.ERROR_WRONG_INPUT);
    }

    [Fact]
    public async Task AFileWithNonsenseEndsAsWithoutAFile()
    {
        // The parser cannot read an option without a name.
        _git.Commit("first", ("mrepo.json", "{}"));
        File.WriteAllText(Path.Combine(_git.Path, "nonsense.rsp"), "-=x\n");

        var (exitCode, error) = await RunAsync("@nonsense.rsp");

        error.ShouldNotContain("Unhandled exception");
        exitCode.ShouldBe(ExitCodes.ERROR_CRASH);
        (await RunAsync("-=x")).ShouldBe((exitCode, error));
    }

    [Fact]
    public async Task AFileThatIsNotThereIsAnInputError()
    {
        _git.Commit("first", ("mrepo.json", "{}"));

        var (exitCode, error) = await RunAsync("@missing.rsp");

        error.ShouldContain("missing.rsp");

        // Only Windows has more than one byte for it.
        ((byte)exitCode).ShouldBe(unchecked((byte)ExitCodes.ERROR_INPUT_PARSING));
    }

    [Fact]
    public async Task TheHistoryNeedsARepository()
    {
        var folder = Path.GetDirectoryName(_git.Path)!;

        (await RunInAsync(folder, "trigger", "history")).ExitCode.ShouldBe(ExitCodes.ERROR_WRONG_PLACE);
    }

    // The output goes to a program here, as in CI/CD or with "mrepo list > list.txt": plain text with a line for each row.
    // On Windows the first rendered line used to end the tool with "The handle is invalid".
    [Fact]
    public async Task TheListIsPlainTextWithoutATerminal()
    {
        const string project = """<Project Sdk="Microsoft.NET.Sdk" />""";
        _git.Commit("first", ("mrepo.json", "{}"), ("src/Shop/Api/src/Api.csproj", project), ("src/Shop/Web/src/Web.csproj", project));

        var (exitCode, output, error) = await RunInAsync(Path.Combine(_git.Path, "src", "Shop"), "list");

        exitCode.ShouldBe(ExitCodes.SUCCESS, output + error);
        var lines = output.ReplaceLineEndings("\n").Split('\n');
        lines[0].ShouldStartWith("# Workstead: Shop ");
        lines.ShouldContain("# Projects");
        lines.Count(line => Regex.IsMatch(line, "^ +> Api +[0-9][^ ]+$")).ShouldBe(1, output);
        lines.Count(line => Regex.IsMatch(line, "^ +> Web +[0-9][^ ]+$")).ShouldBe(1, output);
    }

    private async Task<(int ExitCode, string Error)> RunAsync(params string[] arguments)
    {
        var (exitCode, _, error) = await RunInAsync(_git.Path, arguments);
        return (exitCode, error);
    }

    private static async Task<(int ExitCode, string Output, string Error)> RunInAsync(string folder, params string[] arguments)
    {
        var startInfo = new ProcessStartInfo("dotnet", [Path.Combine(AppContext.BaseDirectory, "42.Monorepo.Cli.dll"), .. arguments])
        {
            WorkingDirectory = folder,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };

        // The tests can run in a job of GitHub Actions, and this repository is not the one of the job.
        startInfo.Environment.Remove("GITHUB_ACTIONS");

        using var process = Process.Start(startInfo).ShouldNotBeNull();
        var output = process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        var error = await process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
        await process.WaitForExitAsync(TestContext.Current.CancellationToken);
        return (process.ExitCode, await output, error);
    }
}
