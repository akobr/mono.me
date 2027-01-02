using _42.Monorepo.Cli.UnitTests.Testing;
using LibGit2Sharp;
using Shouldly;
using Xunit;
using GitCommands = LibGit2Sharp.Commands;

namespace _42.Monorepo.Cli.UnitTests.Commands.Release;

/// <summary>
/// The place, the clone, the remote and the tools that a release without questions needs. When something is wrong, it stops with
/// an exit code and a message, and changes nothing.
/// </summary>
[Collection(nameof(MrepoToolCollection))]
public class UnattendedReleaseChecksTests
{
    [Fact]
    public async Task AFolderWithoutItsOwnVersion_IsTheWrongPlace()
    {
        using var scenario = ReleaseScenario.CreateReleased("fix: a");
        var before = scenario.Git.Describe();

        (await scenario.RunInAsync("src/Shop/Api", "release", "--yes")).ShouldBe(ExitCodes.ERROR_WRONG_PLACE);
        scenario.Errors.ShouldBe("Error: 'src/Shop/Api' has no version.json of its own, so it is released as a part of 'src/Shop'. Run the command there.\n");

        (await scenario.RunInAsync(".", "release", "--yes")).ShouldBe(ExitCodes.ERROR_WRONG_PLACE);
        scenario.Errors.ShouldContain("The whole repository is released only with questions.");

        scenario.Git.Describe().ShouldBe(before);
    }

    [Fact]
    public async Task AFolderWithTheVersionOfTheRepository_IsTheWrongPlace()
    {
        using var scenario = ReleaseScenario.CreateReleased("fix: a");
        scenario.Git.Write("src/Other/Api/src/Api.csproj", "<Project />");
        scenario.Git.Commit("feat: another one");
        scenario.Git.Push();

        (await scenario.RunInAsync("src/Other", "release", "--yes")).ShouldBe(ExitCodes.ERROR_WRONG_PLACE);

        scenario.Errors.ShouldBe("Error: 'src/Other' has no version.json of its own, so it is released as a part of the whole repository.\n");
    }

    [Fact]
    public async Task AFolderWithoutAnyVersion_IsTheWrongPlace()
    {
        using var git = new GitSandbox(version: null);
        var console = ScriptedConsole.CreateWithoutTerminal();

        (await MrepoTool.RunAsync(git, ReleaseScenario.SHOP, console, "release", "--yes")).ShouldBe(ExitCodes.ERROR_WRONG_PLACE);

        console.Errors.ShouldBe("Error: There is no version.json for 'src/Shop', so it cannot be released.\n");
    }

    [Fact]
    public async Task AnotherBranch_IsTheWrongPlace()
    {
        using var scenario = ReleaseScenario.CreateReleased("fix: a");
        GitCommands.Checkout(scenario.Git.Repository, scenario.Git.Repository.CreateBranch("topic"));

        await scenario.ShouldStopAsync(ExitCodes.ERROR_WRONG_PLACE, "The branch 'topic' is not one to release from.", "release", "--yes");
    }

    [Fact]
    public async Task ADetachedHead_IsTheWrongPlace()
    {
        using var scenario = ReleaseScenario.CreateReleased("fix: a");
        GitCommands.Checkout(scenario.Git.Repository, scenario.Git.Repository.Head.Tip);

        await scenario.ShouldStopAsync(ExitCodes.ERROR_WRONG_PLACE, "HEAD is detached", "release", "--yes");
    }

    [Fact]
    public async Task AShallowClone_IsRefused()
    {
        using var scenario = ReleaseScenario.CreateReleased("fix: a");
        scenario.MakeShallow();

        (await scenario.RunAsync("release", "--yes")).ShouldBe(ExitCodes.ERROR_WRONG_INPUT);

        scenario.Errors.ShouldContain("'fetch-depth: 0' of actions/checkout");
    }

    /// <summary>
    /// As after 'git init', or after a switch to a new branch without a history.
    /// </summary>
    [Fact]
    public async Task ARepositoryWithoutACommit_IsRefused()
    {
        using var scenario = ReleaseScenario.CreateReleased("fix: a");
        scenario.Git.Repository.Refs.Remove(ReleaseScenario.MAIN);

        (await scenario.RunAsync("release", "--yes")).ShouldBe(ExitCodes.ERROR_WRONG_INPUT);
        scenario.Errors.ShouldBe("Error: The repository has no commit yet.\n");

        (await scenario.RunAsync("release", "tag", "--yes")).ShouldBe(ExitCodes.ERROR_WRONG_INPUT);
        scenario.Errors.ShouldBe("Error: The repository has no commit yet.\n");
    }

    /// <summary>
    /// The remote is fetched from one repository and pushed to another one, such as a fork, which has its own branch.
    /// </summary>
    [Fact]
    public async Task ARepositoryOfThePushThatIsBehind_IsRefused()
    {
        using var scenario = ReleaseScenario.CreateReleased("fix: a", "fix: b");
        using var fork = scenario.PushToFork();
        fork.Refs.UpdateTarget(ReleaseScenario.MAIN, scenario.Git.Repository.Lookup<Commit>("HEAD~1").Sha);

        await scenario.ShouldStopAsync(ExitCodes.ERROR_WRONG_INPUT, "The branch 'main' has commits that are not on 'origin'.", "release", "--yes");
        await scenario.ShouldPassAndChangeNothingAsync("release", "--dry-run", "--publish", "branch");
    }

    [Theory]
    [InlineData("src/Shop/new.txt")]
    [InlineData("src/Shop/change-1.txt")]
    public async Task StagedChanges_AreRefused(string file)
    {
        using var scenario = ReleaseScenario.CreateReleased("fix: a");
        scenario.Git.Write(file, "staged");
        GitCommands.Stage(scenario.Git.Repository, file);

        await scenario.ShouldStopAsync(ExitCodes.ERROR_WRONG_INPUT, $"Other changes are staged. Commit or unstage them first:\n  - {file}\n", "release", "--yes");
    }

    [Fact]
    public async Task AVersionFileWithChanges_IsRefused()
    {
        using var scenario = ReleaseScenario.CreateReleased("fix: a");
        scenario.WriteVersion("1.5.0");

        await scenario.ShouldStopAsync(ExitCodes.ERROR_WRONG_INPUT, "The file 'src/Shop/version.json' has changes without a commit.", "release", "--yes");
    }

    [Fact]
    public async Task AVersionFileWithoutACommit_IsRefused()
    {
        using var git = new GitSandbox("0.1");
        git.Write(ReleaseScenario.VERSION_FILE, """{ "version": "1.0.0" }""");
        var console = ScriptedConsole.CreateWithoutTerminal();

        (await MrepoTool.RunAsync(git, ReleaseScenario.SHOP, console, "release", "--yes", "--version", "1.0.0")).ShouldBe(ExitCodes.ERROR_WRONG_INPUT);

        console.Errors.ShouldContain("The file 'src/Shop/version.json' is not in the last commit.");
    }

    [Fact]
    public async Task ACommitThatIsNotPushed_IsRefused()
    {
        using var scenario = ReleaseScenario.CreateReleased("fix: a");
        scenario.Git.Commit("fix: b");

        await scenario.ShouldStopAsync(ExitCodes.ERROR_WRONG_INPUT, "The branch 'main' has commits that are not on 'origin'. Push them first.", "release", "--yes");
    }

    [Theory]
    [InlineData("push")]
    [InlineData("pr")]
    [InlineData("branch")]
    public async Task AnOldClone_IsRefused(string publishing)
    {
        using var scenario = ReleaseScenario.CreateReleased("fix: a", "fix: b");
        scenario.Git.Repository.Reset(ResetMode.Hard, "HEAD~1");

        await scenario.ShouldStopAsync(ExitCodes.ERROR_WRONG_INPUT, "Run 'git pull --tags origin main' first.", "release", "--yes", "--publish", publishing);
    }

    /// <summary>
    /// The clone has never seen the last commit of the remote, as in a real one.
    /// </summary>
    [Fact]
    public async Task ARemoteWithAnUnknownCommit_IsRefused()
    {
        using var scenario = ReleaseScenario.CreateReleased("fix: a");
        ReleaseScenario.CommitTo(scenario.Git.Remote, scenario.Git.Remote.Branches["main"].Tip);

        await scenario.ShouldStopAsync(ExitCodes.ERROR_WRONG_INPUT, "is not at the same commit as on 'origin'", "release", "--yes");
    }

    [Fact]
    public async Task AMissingTag_IsRefused()
    {
        using var scenario = ReleaseScenario.CreateReleased("fix: a");
        scenario.Git.Repository.Tags.Remove("Shop/v.1.0.0");

        await scenario.ShouldStopAsync(
            ExitCodes.ERROR_WRONG_INPUT,
            "Run 'git fetch --tags origin' first. Missing:\n  - Shop/v.1.0.0\n",
            "release",
            "--yes",
            "--version",
            "3.0.0");
    }

    [Theory]
    [InlineData("Shop/Api/v.1.0.0")]
    [InlineData("v.5.0.0")]
    [InlineData("Shop/v.next")]
    public async Task AMissingTagOfSomethingElse_DoesNotMatter(string tag)
    {
        using var scenario = ReleaseScenario.CreateReleased("fix: a");
        scenario.Git.Remote.ApplyTag(tag);

        await scenario.ShouldPassAndChangeNothingAsync("release", "--dry-run");
    }

    [Fact]
    public async Task ABranchThatIsNotOnTheRemote_IsRefused()
    {
        using var scenario = ReleaseScenario.CreateReleased("fix: a");
        scenario.Git.Remote.Refs.Add("refs/heads/other", scenario.Git.Remote.Refs[ReleaseScenario.MAIN].TargetIdentifier);
        scenario.Git.Remote.Refs.Remove(ReleaseScenario.MAIN);

        await scenario.ShouldStopAsync(ExitCodes.ERROR_WRONG_INPUT, "The remote 'origin' has no branch 'main'. Push it first.", "release", "--yes");
    }

    [Fact]
    public async Task ARemoteThatCannotBeRead_IsRefusedWithoutItsPassword()
    {
        using var scenario = ReleaseScenario.CreateReleased("fix: a");

        // Nothing listens on the port, so git fails at once.
        scenario.Git.Repository.Network.Remotes.Update("origin", remote => remote.Url = "http://robot:secret-token@127.0.0.1:1/shop.git");

        await scenario.ShouldStopAsync(ExitCodes.ERROR_WRONG_INPUT, "The remote 'origin' cannot be read.", "release", "--yes");

        scenario.Errors.ShouldContain("127.0.0.1");
        (scenario.Output + scenario.Errors).ShouldNotContain("secret-token");
    }

    /// <summary>
    /// Nothing is pushed, but without the remote nobody would notice that a tag is missing. Only a clone without any remote is fine.
    /// </summary>
    [Fact]
    public async Task ALocalBranch_NeedsTheRemoteToo()
    {
        using var scenario = ReleaseScenario.CreateReleased("fix: a");
        scenario.Git.Repository.Network.Remotes.Rename("origin", "upstream");

        await scenario.ShouldStopAsync(ExitCodes.ERROR_WRONG_INPUT, "There is no remote 'origin'.", "release", "--yes", "--publish", "branch");
        await scenario.ShouldPassAndChangeNothingAsync("release", "--dry-run", "--publish", "branch", "--remote", "upstream");

        scenario.Git.Repository.Network.Remotes.Remove("upstream");
        await scenario.ShouldPassAndChangeNothingAsync("release", "--dry-run", "--publish", "branch");
    }

    /// <summary>
    /// A URL instead of a name can come from a variable of a pipeline, with a password in it.
    /// </summary>
    [Theory]
    [InlineData("https://robot:secret-token@example.com/shop.git", "There is no remote 'https://example.com/shop.git'.")]
    [InlineData("upstream", "There is no remote 'upstream'.")]
    [InlineData("", "There is no remote ''.")]
    public async Task ARemoteThatIsNotThere_IsRefusedWithoutItsPassword(string remote, string message)
    {
        using var scenario = ReleaseScenario.CreateReleased("fix: a");

        await scenario.ShouldStopAsync(ExitCodes.ERROR_WRONG_INPUT, message, "release", "--yes", "--remote", remote);
        scenario.Errors.ShouldNotContain("secret-token");

        await scenario.ShouldStopAsync(ExitCodes.ERROR_WRONG_INPUT, "There is no release commit", "release", "tag", "Shop/v.1.1.0", "--yes", "--remote", remote);
    }

    /// <summary>
    /// Git pushes to one after another, so the first one would have the release when the second one refuses it.
    /// </summary>
    [Theory]
    [InlineData("push")]
    [InlineData("pr")]
    public async Task ARemoteWithTwoRepositories_IsRefused(string publishing)
    {
        using var scenario = ReleaseScenario.CreateReleased("fix: a");
        scenario.AddMirror();

        await scenario.ShouldStopAsync(
            ExitCodes.ERROR_WRONG_INPUT, "The remote 'origin' is pushed to 2 repositories", "release", "--dry-run", "--publish", publishing);
        await scenario.ShouldPassAndChangeNothingAsync("release", "--dry-run", "--publish", "branch");
    }

    /// <summary>
    /// The release was done again on another commit, and this clone still has the old tag.
    /// </summary>
    [Fact]
    public async Task ATagAtAnotherCommitThanOnTheRemote_IsRefused()
    {
        using var scenario = ReleaseScenario.CreateReleased("fix: a", "fix: b");
        scenario.Git.Remote.Refs.UpdateTarget("refs/tags/Shop/v.1.0.0", scenario.Git.Repository.Lookup<Commit>("HEAD~1").Sha);

        await scenario.ShouldStopAsync(ExitCodes.ERROR_WRONG_INPUT, "Run 'git fetch --tags --force origin'", "release", "--yes");

        scenario.Errors.ShouldEndWith("\n  - Shop/v.1.0.0\n");
    }

    /// <summary>
    /// The release commit would replace it by a folder with only the notes.
    /// </summary>
    [Theory]
    [InlineData("docs", Mode.SymbolicLink)]
    [InlineData("docs", Mode.GitLink)]
    [InlineData("docs/Shop", Mode.GitLink)]
    [InlineData("docs/Shop/release-notes", Mode.NonExecutableFile)]
    public async Task ALinkOrASubmoduleInsteadOfTheFolderOfTheNotes_IsRefused(string path, Mode mode)
    {
        using var scenario = ReleaseScenario.CreateReleased("fix: a");
        await scenario.CommitEntryAsync(path, mode);

        await scenario.ShouldStopAsync(ExitCodes.ERROR_WRONG_INPUT, $"because '{path}' is no folder in git", "release", "--dry-run");
    }

    [Fact]
    public async Task AVersionFileThatIsALink_IsRefused()
    {
        using var scenario = ReleaseScenario.CreateReleased("fix: a");
        await scenario.CommitEntryAsync(ReleaseScenario.VERSION_FILE, Mode.SymbolicLink);

        await scenario.ShouldStopAsync(ExitCodes.ERROR_WRONG_INPUT, $"The file '{ReleaseScenario.VERSION_FILE}' is a link in git", "release", "--dry-run");
    }

    [Fact]
    public async Task NoIdentity_IsRefused()
    {
        using var scenario = ReleaseScenario.CreateReleased("fix: a");

        // An empty name is no name, also when the machine has one in its own settings.
        scenario.Git.Repository.Config.Set("user.name", string.Empty);

        await scenario.ShouldStopAsync(ExitCodes.ERROR_WRONG_INPUT, "Set 'user.name' and 'user.email' with 'git config'", "release", "--yes");
    }

    [Fact]
    public async Task APullRequest_NeedsGh()
    {
        using var scenario = ReleaseScenario.CreateReleased("fix: a");

        scenario.Processes.IsGitHubInstalled = false;
        await scenario.ShouldStopAsync(ExitCodes.ERROR_WRONG_INPUT, "'gh' is not installed", "release", "--yes", "--publish", "pr");
        await scenario.ShouldPassAndChangeNothingAsync("release", "--dry-run");

        scenario.Processes.IsGitHubInstalled = true;
        scenario.Processes.RepositoryAnswer = new(4, string.Empty, "To get started with GitHub CLI, please run:  gh auth login");
        await scenario.ShouldStopAsync(
            ExitCodes.ERROR_WRONG_INPUT, "Sign in with 'gh auth login', or set GH_TOKEN.", "release", "--dry-run", "--publish", "pr");

        // A server that is only in the SSH settings of the user.
        scenario.Processes.RepositoryAnswer = new(1, string.Empty, "error connecting to work\ncheck your internet connection or https://githubstatus.com");
        await scenario.ShouldStopAsync(
            ExitCodes.ERROR_WRONG_INPUT, "not an alias of the SSH settings.\n  error connecting to work\n", "release", "--dry-run", "--publish", "pr");
        scenario.Errors.ShouldNotContain("Sign in");
    }

    [Fact]
    public async Task AVersionFileThatIsBroken_IsRefused()
    {
        using var scenario = ReleaseScenario.CreateReleased("fix: a");
        scenario.Git.Write(ReleaseScenario.VERSION_FILE, "{ \"version\": \"1.0.0\", ");
        scenario.Git.Commit("fix: break it");
        scenario.Git.Push();
        var before = scenario.Git.Describe();

        var exitCode = await scenario.RunAsync("release", "--yes", "--version", "1.0.1");

        exitCode.ShouldNotBe(ExitCodes.SUCCESS);
        scenario.Git.Describe().ShouldBe(before);
    }
}
