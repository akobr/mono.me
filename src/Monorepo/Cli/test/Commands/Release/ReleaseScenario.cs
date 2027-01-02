using _42.Monorepo.Cli.Processes;
using _42.Monorepo.Cli.UnitTests.Testing;
using LibGit2Sharp;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Moq;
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
        Processes = new ScriptedProcesses(Stopping.Token);
        WriteVersion(version);
        Git.Commit("feat: give the shop its version");
    }

    public GitSandbox Git { get; }

    public ScriptedProcesses Processes { get; }

    /// <summary>
    /// Gets what stops the tool, as Ctrl+C does.
    /// </summary>
    public CancellationTokenSource Stopping { get; } = new();

    public string Output { get; private set; } = string.Empty;

    public string Errors { get; private set; } = string.Empty;

    public string ForkPath { get; private set; } = string.Empty;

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

    /// <summary>
    /// Stops the tool, as Ctrl+C does: in a thread of its own, which waits until the tool is done.
    /// </summary>
    public void Stop()
    {
        _ = Task.Run(Stopping.Cancel);
        Stopping.Token.WaitHandle.WaitOne();
    }

    /// <summary>
    /// Gives the remote an address where nothing listens, so git fails at once.
    /// </summary>
    public void LoseRemote()
    {
        Git.Repository.Network.Remotes.Update("origin", remote => remote.Url = "http://127.0.0.1:1/shop.git");
    }

    /// <summary>
    /// Does in the clone what the 'git fetch' of an editor does: it gets a new tag of the remote.
    /// </summary>
    public void FetchTag(string tag)
    {
        Git.Repository.Tags.Add(tag, Git.Repository.Lookup<Commit>(Git.Remote.Tags[tag].PeeledTarget.Sha));
    }

    /// <summary>
    /// Locks a tag of the clone, as another git does while it writes it.
    /// </summary>
    public void LockTag(string tag)
    {
        var path = Path.Combine(Git.Path, ".git", "refs", "tags", $"{tag}.lock");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, string.Empty);
    }

    /// <summary>
    /// Adds a commit to the main branch of a remote, which the clone does not know.
    /// </summary>
    public static void CommitTo(Repository remote, Commit parent)
    {
        var commit = remote.ObjectDatabase.CreateCommit(parent.Author, parent.Author, "fix: elsewhere", parent.Tree, [parent], prettifyMessage: false);
        remote.Refs.UpdateTarget(MAIN, commit.Sha);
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
            return await MrepoTool.RunAsync(Git, folder, console, ReplaceServices, arguments);
        }
        finally
        {
            (Output, Errors) = (console.Output, console.Errors);
        }

        void ReplaceServices(IServiceCollection services)
        {
            services.AddSingleton<IProcessRunner>(Processes);
            services.AddSingleton(Mock.Of<IHostApplicationLifetime>(lifetime => lifetime.ApplicationStopping == Stopping.Token));
        }
    }

    /// <summary>
    /// Adds a second repository that the remote 'origin' is pushed to.
    /// </summary>
    public void AddMirror()
    {
        const string key = "remote.origin.pushurl";
        Git.Repository.Config.Add(key, Git.Remote.Info.Path.Replace('\\', '/'));
        Git.Repository.Config.Add(key, "https://example.com/mirror.git");
    }

    /// <summary>
    /// Creates a copy of the remote, and pushes 'origin' there. It is still fetched from the first one.
    /// </summary>
    /// <returns>The copy, which has the path <see cref="ForkPath"/>.</returns>
    public Repository PushToFork()
    {
        ForkPath = Path.Combine(Git.Path, ".git", "fork");
        Repository.Clone(Git.Remote.Info.Path, ForkPath, new CloneOptions { IsBare = true });
        Git.Repository.Config.Add("remote.origin.pushurl", ForkPath.Replace('\\', '/'));
        return new Repository(ForkPath);
    }

    /// <summary>
    /// Makes the clone one with only the last commit, as actions/checkout does by default.
    /// </summary>
    public void MakeShallow()
    {
        File.WriteAllText(Path.Combine(Git.Path, ".git", "shallow"), $"{Git.Repository.Head.Tip.Sha}\n");
    }

    /// <summary>
    /// Commits something that is not a file, and pushes it. In the working tree nothing changes, because there it needs rights that
    /// not every user of Windows has.
    /// </summary>
    public async Task CommitEntryAsync(string path, Mode mode)
    {
        var (repository, parent) = (Git.Repository, Git.Repository.Head.Tip);
        var tree = TreeDefinition.From(parent);

        if (mode is Mode.GitLink)
        {
            tree.AddGitLink(path, parent.Id);
        }
        else
        {
            using var content = new MemoryStream("elsewhere"u8.ToArray());
            tree.Add(path, repository.ObjectDatabase.CreateBlob(content), mode);
        }

        var commit = repository.ObjectDatabase.CreateCommit(
            parent.Author, parent.Committer, "fix: link it", repository.ObjectDatabase.CreateTree(tree), [parent], prettifyMessage: false);
        repository.Refs.UpdateTarget(MAIN, commit.Sha);
        await ProcessRunners.Create().RunAsync("git", ["read-tree", "HEAD"], Git.Path, new Dictionary<string, string>());
        Git.Push();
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
        AddHook(Git.Remote, name, script);
    }

    public static void AddHook(Repository repository, string name, string script)
    {
        var path = Path.Combine(repository.Info.Path, "hooks", name);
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
        Stopping.Dispose();
    }
}
