using _42.Monorepo.Cli.Processes;
using _42.Monorepo.Cli.UnitTests.Testing;
using LibGit2Sharp;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace _42.Monorepo.Cli.UnitTests.Commands.Release;

/// <summary>
/// The workstead 'Shop' with its own version, a remote, and a pipeline that runs the tool: there is no terminal, so a question
/// fails the test.
/// </summary>
internal sealed class ReleaseScenario : IDisposable
{
    public const string SHOP = "src/Shop";
    public const string VERSION_FILE = "src/Shop/version.json";
    public const string MAIN = "refs/heads/main";

    /// <param name="version">The version in the version.json of the workstead.</param>
    public ReleaseScenario(string version = "1.0.0")
    {
        Git = new GitSandbox("0.1");
        WriteVersion(version);
        Git.Commit("feat: give the shop its version");
    }

    public GitSandbox Git { get; }

    public ScriptedProcesses Processes { get; } = new();

    public string Output { get; private set; } = string.Empty;

    public string Errors { get; private set; } = string.Empty;

    /// <summary>
    /// Creates a shop with the release 1.0.0, the changes since then, and all of it on the remote.
    /// </summary>
    public static ReleaseScenario CreateReleased(params string[] changes)
    {
        return CreateReleasedAs("1.0.0", changes);
    }

    public static ReleaseScenario CreateReleasedAs(string version, params string[] changes)
    {
        var scenario = new ReleaseScenario(version);
        scenario.Git.Repository.ApplyTag($"Shop/v.{version}");

        foreach (var change in changes)
        {
            scenario.Git.Commit(change);
        }

        scenario.Git.Push();
        return scenario;
    }

    public void WriteVersion(string version)
    {
        Git.Write(VERSION_FILE, $$"""{ "version": "{{version}}", "inherit": true, "pathFilters": [ "." ] }""");
    }

    public Task<int> RunAsync(params string[] arguments)
    {
        return RunInAsync(SHOP, arguments);
    }

    public async Task<int> RunInAsync(string folder, params string[] arguments)
    {
        var console = ScriptedConsole.CreateWithoutTerminal();

        try
        {
            return await MrepoTool.RunAsync(Git, folder, console, services => services.AddSingleton<IProcessRunner>(Processes), arguments);
        }
        finally
        {
            (Output, Errors) = (console.Output, console.Errors);
        }
    }

    /// <summary>
    /// Runs a command that has to stop with this exit code and a part of this message, and has to change nothing.
    /// </summary>
    public async Task ShouldStopAsync(int exitCode, string message, params string[] arguments)
    {
        var before = Git.Describe();

        var actual = await RunAsync(arguments);

        (exitCode is ExitCodes.WARNING_NO_WORK_NEEDED ? Output : Errors).ShouldContain(message);
        actual.ShouldBe(exitCode);
        Git.Describe().ShouldBe(before);
    }

    public async Task ShouldPassAndChangeNothingAsync(params string[] arguments)
    {
        var before = Git.Describe();

        var exitCode = await RunAsync(arguments);

        Errors.ShouldBeEmpty();
        exitCode.ShouldBe(ExitCodes.SUCCESS);
        Git.Describe().ShouldBe(before);
    }

    /// <summary>
    /// Adds a script that git runs on the remote.
    /// </summary>
    public void AddHook(string name, string script)
    {
        var path = Path.Combine(Git.Remote.Info.Path, "hooks", name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, $"#!/bin/sh\n{script}\n");

        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    /// <summary>
    /// Checks the release commit: its parent, its message, and the only two files it may change.
    /// </summary>
    public void ShouldBeReleaseCommit(Commit commit, Commit parent, string version)
    {
        commit.Message.ShouldBe($"release: release of Shop/v.{version}\n");
        commit.Parents.ShouldHaveSingleItem().Sha.ShouldBe(parent.Sha);
        commit.Author.Name.ShouldBe("Test");
        commit.Author.Email.ShouldBe("test@example.com");

        Git.Repository.Diff.Compare<TreeChanges>(parent.Tree, commit.Tree)
            .Select(change => change.Path)
            .ShouldBe([GetNotesPath(version), VERSION_FILE], ignoreOrder: true);

        ReadFile(commit, VERSION_FILE).ShouldContain($"\"version\": \"{version}\"");
    }

    public static string GetNotesPath(string version) => $"docs/Shop/release-notes/{version}.md";

    public static string ReadFile(Commit commit, string path)
    {
        return commit[path].ShouldNotBeNull().Target.Peel<Blob>().GetContentText();
    }

    public void Dispose()
    {
        Git.Dispose();
    }
}
