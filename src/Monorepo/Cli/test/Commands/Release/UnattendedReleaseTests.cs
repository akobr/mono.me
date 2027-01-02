using _42.Monorepo.Cli.Processes;
using _42.Monorepo.Cli.Triggers;
using _42.Monorepo.Cli.UnitTests.Testing;
using LibGit2Sharp;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Shouldly;
using Xunit;

namespace _42.Monorepo.Cli.UnitTests.Commands.Release;

/// <summary>
/// Whole releases without a question, on a real repository with a real remote.
/// </summary>
[Collection(nameof(MrepoToolCollection))]
public class UnattendedReleaseTests
{
    [Theory]
    [InlineData("fix: add the cart", "1.0.1")]
    [InlineData("feat: add the cart", "1.1.0")]
    [InlineData("feat!: add the cart", "2.0.0")]
    public async Task Push_ReleasesToTheBranch(string change, string version)
    {
        using var scenario = ReleaseScenario.CreateReleased(change);
        var (git, parent) = (scenario.Git, scenario.Git.Repository.Head.Tip);

        (await scenario.RunAsync("release", "--yes")).ShouldBe(ExitCodes.SUCCESS);

        var commit = git.Repository.Head.Tip;
        scenario.ShouldBeReleaseCommit(commit, parent, version);
        git.Repository.Head.FriendlyName.ShouldBe("main");
        git.Repository.Tags[$"Shop/v.{version}"].Target.Sha.ShouldBe(commit.Sha);
        git.Remote.Branches["main"].Tip.Sha.ShouldBe(commit.Sha);
        git.Remote.Tags[$"Shop/v.{version}"].Target.Sha.ShouldBe(commit.Sha);
        git.Repository.RetrieveStatus().IsDirty.ShouldBeFalse();
        git.Read(ReleaseScenario.GetNotesPath(version)).ShouldContain("add the cart");
        scenario.Errors.ShouldBeEmpty();
        scenario.Output.ShouldEndWith($"\nPushing to 'origin'...\nReleased Shop/v.{version} at commit {commit.Sha[..7]}.\n");
    }

    [Fact]
    public async Task Push_ShowsTheRelease()
    {
        using var scenario = ReleaseScenario.CreateReleased("feat: a", "fix: b", "docs: c", "something else");

        (await scenario.RunAsync("release", "-y")).ShouldBe(ExitCodes.SUCCESS);

        scenario.Output.ShouldStartWith("""
            Release of workstead Shop
              Branch:        main
              Last release:  1.0.0
              Changes:       0 major, 1 minor, 1 patch, 1 harmless, 1 unknown
              Version:       1.1.0
              Version file:  src/Shop/version.json (1.0.0 -> 1.1.0)
              Notes:         docs/Shop/release-notes/1.1.0.md
              Tag:           Shop/v.1.1.0
              Publish:       push the commit and the tag to main on origin

            """.ReplaceLineEndings("\n"));
    }

    /// <summary>
    /// The second release counts only from the first one, whose commit and tag the same command has made.
    /// </summary>
    [Fact]
    public async Task Push_CanBeRepeated()
    {
        using var scenario = ReleaseScenario.CreateReleased("feat: add the cart");

        (await scenario.RunAsync("release", "--yes")).ShouldBe(ExitCodes.SUCCESS);
        await scenario.ShouldStopAsync(ExitCodes.WARNING_NO_WORK_NEEDED, "Nothing to release", "release", "--yes");

        scenario.Git.Commit("fix: repair the cart");
        scenario.Git.Push();
        (await scenario.RunAsync("release", "--yes")).ShouldBe(ExitCodes.SUCCESS);

        scenario.Git.Remote.Tags.Select(tag => tag.FriendlyName).ShouldBe(["Shop/v.1.0.0", "Shop/v.1.1.0", "Shop/v.1.1.1"]);
        scenario.Git.Read(ReleaseScenario.GetNotesPath("1.1.1")).ShouldContain("repair the cart");
        scenario.Git.Read(ReleaseScenario.GetNotesPath("1.1.1")).ShouldNotContain("add the cart");
    }

    /// <summary>
    /// A build leaves files behind, and they have nothing to do with the release.
    /// </summary>
    [Fact]
    public async Task Push_LeavesOtherFilesAsTheyAre()
    {
        using var scenario = ReleaseScenario.CreateReleased("fix: a");
        scenario.Git.Write("src/Shop/change-1.txt", "changed by hand");
        scenario.Git.Write("src/Shop/new.txt", "new");
        var parent = scenario.Git.Repository.Head.Tip;

        (await scenario.RunAsync("release", "--yes")).ShouldBe(ExitCodes.SUCCESS);

        scenario.ShouldBeReleaseCommit(scenario.Git.Repository.Head.Tip, parent, "1.0.1");
        scenario.Git.Read("src/Shop/change-1.txt").ShouldBe("changed by hand");
        scenario.Git.Repository.RetrieveStatus().Modified.ShouldHaveSingleItem().FilePath.ShouldBe("src/Shop/change-1.txt");
        scenario.Git.Repository.RetrieveStatus().Untracked.ShouldHaveSingleItem().FilePath.ShouldBe("src/Shop/new.txt");
    }

    [Fact]
    public async Task Push_KeepsAVersionThatIsAlreadyInTheFile()
    {
        using var scenario = ReleaseScenario.CreateReleased();
        scenario.WriteVersion("1.1.0");
        scenario.Git.Commit("feat: a");
        scenario.Git.Push();
        var parent = scenario.Git.Repository.Head.Tip;

        (await scenario.RunAsync("release", "--yes")).ShouldBe(ExitCodes.SUCCESS);

        var commit = scenario.Git.Remote.Branches["main"].Tip;
        commit[ReleaseScenario.VERSION_FILE].Target.Sha.ShouldBe(parent[ReleaseScenario.VERSION_FILE].Target.Sha);
        scenario.Output.ShouldContain("Version file:  src/Shop/version.json (not changed)\n");
    }

    /// <summary>
    /// As on Windows, where git changes the ends of the lines between the file and the commit.
    /// </summary>
    [Fact]
    public async Task Push_CommitsTheEndsOfLinesAsGitDoes()
    {
        using var scenario = ReleaseScenario.CreateReleased("fix: a");
        scenario.Git.Repository.Config.Set("core.autocrlf", true);

        (await scenario.RunAsync("release", "--yes")).ShouldBe(ExitCodes.SUCCESS);

        var commit = scenario.Git.Repository.Head.Tip;
        ReleaseScenario.ReadFile(commit, ReleaseScenario.VERSION_FILE).ShouldNotContain("\r");
        ReleaseScenario.ReadFile(commit, ReleaseScenario.GetNotesPath("1.0.1")).ShouldNotContain("\r");
        scenario.Git.Repository.RetrieveStatus().IsDirty.ShouldBeFalse();
    }

    [Fact]
    public async Task Push_GoesToTheRepositoryOfThePush()
    {
        using var scenario = ReleaseScenario.CreateReleased("fix: a");
        using var fork = scenario.PushToFork();

        (await scenario.RunAsync("release", "--yes")).ShouldBe(ExitCodes.SUCCESS);

        fork.Tags["Shop/v.1.0.1"].Target.Sha.ShouldBe(fork.Branches["main"].Tip.Sha);
        scenario.Git.Remote.Tags["Shop/v.1.0.1"].ShouldBeNull();
    }

    /// <summary>
    /// Somebody pushes between the check of the remote and the push of the release.
    /// </summary>
    [Fact]
    public async Task Push_WhenTheRemoteMovesInTheMeantime_ChangesNothing()
    {
        using var scenario = ReleaseScenario.CreateReleased("fix: a");
        var before = string.Empty;
        scenario.Processes.BeforePush = () =>
        {
            var tip = scenario.Git.Remote.Branches["main"].Tip;
            var signature = new Signature("Other", "other@example.com", DateTimeOffset.UnixEpoch);
            var commit = scenario.Git.Remote.ObjectDatabase.CreateCommit(signature, signature, "fix: b", tip.Tree, [tip], prettifyMessage: false);
            scenario.Git.Remote.Refs.UpdateTarget(ReleaseScenario.MAIN, commit.Sha);
            before = scenario.Git.Describe();
        };

        (await scenario.RunAsync("release", "--yes")).ShouldBe(ExitCodes.ERROR_WRONG_INPUT);

        scenario.Git.Describe().ShouldBe(before);
        scenario.Git.Remote.Tags["Shop/v.1.0.1"].ShouldBeNull();
        scenario.Errors.ShouldContain("The push to 'origin' failed, so nothing has been released, and nothing has changed in this clone.");
        scenario.Errors.ShouldContain("[rejected]");
    }

    [Fact]
    public async Task Push_ToABranchThatTakesOnlyPullRequests_SaysWhatToUse()
    {
        using var scenario = ReleaseScenario.CreateReleased("fix: a");
        scenario.AddHook("pre-receive", "echo 'protected branch hook declined' >&2; exit 1");

        await scenario.ShouldStopAsync(ExitCodes.ERROR_WRONG_INPUT, "use '--publish pr'", "release", "--yes");

        scenario.Errors.ShouldContain("protected branch hook declined");
    }

    [Fact]
    public async Task Push_WhenAHookOfTheCloneRefusesIt_ShowsItsReason()
    {
        using var scenario = ReleaseScenario.CreateReleased("fix: a");
        ReleaseScenario.AddHook(scenario.Git.Repository, "pre-push", "echo 2 tests have failed; exit 1");

        await scenario.ShouldStopAsync(ExitCodes.ERROR_WRONG_INPUT, "so nothing has been released", "release", "--yes");

        scenario.Errors.ShouldContain("\n  2 tests have failed\n  error: failed to push some refs");
    }

    /// <summary>
    /// The remote has taken the release, and only the answer is lost.
    /// </summary>
    [Fact]
    public async Task Push_WhenTheConnectionBreaksAfterIt_IsReleased()
    {
        using var scenario = ReleaseScenario.CreateReleased("fix: a");
        var parent = scenario.Git.Repository.Head.Tip;
        scenario.Processes.IsAnswerOfPushLost = true;

        (await scenario.RunAsync("release", "--yes")).ShouldBe(ExitCodes.SUCCESS);

        scenario.ShouldBeReleaseCommit(scenario.Git.Repository.Head.Tip, parent, "1.0.1");
        scenario.Git.Repository.Tags["Shop/v.1.0.1"].ShouldNotBeNull();
        scenario.Errors.ShouldBeEmpty();
    }

    /// <summary>
    /// Nobody can say if the remote has the release.
    /// </summary>
    [Theory]
    [InlineData("push", "so the release can be there or not. Look if it has the tag 'Shop/v.1.0.1'.")]
    [InlineData("pr", "so the branch can be there or not. There is no pull request.")]
    public async Task Push_WhenTheRemoteIsGone_SaysWhereToLook(string publishing, string message)
    {
        using var scenario = ReleaseScenario.CreateReleased("fix: a");
        scenario.Processes.BeforePush = scenario.LoseRemote;

        await scenario.ShouldStopAsync(ExitCodes.ERROR_WRONG_INPUT, message, "release", "--yes", "--publish", publishing);
    }

    /// <summary>
    /// The notes are written by somebody else just before the branch moves, and git does not overwrite them. The release is out,
    /// so this is no failure.
    /// </summary>
    [Fact]
    public async Task Push_WhenTheCloneCannotFollow_IsStillReleased()
    {
        using var scenario = ReleaseScenario.CreateReleased("fix: a");
        var parent = scenario.Git.Repository.Head.Tip;
        scenario.Processes.BeforePush = () => scenario.Git.Write(ReleaseScenario.GetNotesPath("1.0.1"), "by hand");

        (await scenario.RunAsync("release", "--yes")).ShouldBe(ExitCodes.SUCCESS);

        scenario.ShouldBeReleaseCommit(scenario.Git.Remote.Branches["main"].Tip, parent, "1.0.1");
        scenario.Git.Repository.Head.Tip.Sha.ShouldBe(parent.Sha);
        scenario.Git.Read(ReleaseScenario.GetNotesPath("1.0.1")).ShouldBe("by hand");
        scenario.Output.ShouldContain("The branch 'main' of this clone could not follow. Run 'git merge --ff-only Shop/v.1.0.1'.\n");
    }

    /// <summary>
    /// An editor often runs 'git fetch' in the background, and it gets the new tag too.
    /// </summary>
    [Fact]
    public async Task Push_WhenTheCloneGetsTheTagInTheMeantime_IsReleased()
    {
        using var scenario = ReleaseScenario.CreateReleased("fix: a");
        scenario.Processes.AfterPush = () => scenario.FetchTag("Shop/v.1.0.1");

        (await scenario.RunAsync("release", "--yes")).ShouldBe(ExitCodes.SUCCESS);

        var commit = scenario.Git.Remote.Branches["main"].Tip;
        scenario.Git.Repository.Head.Tip.Sha.ShouldBe(commit.Sha);
        scenario.Output.ShouldEndWith($"Pushing to 'origin'...\nReleased Shop/v.1.0.1 at commit {commit.Sha[..7]}.\n");
    }

    /// <summary>
    /// The release is out, so this is no failure.
    /// </summary>
    [Fact]
    public async Task Push_WhenTheCloneCannotHaveTheTag_IsStillReleased()
    {
        using var scenario = ReleaseScenario.CreateReleased("fix: a");
        scenario.Processes.AfterPush = () => scenario.LockTag("Shop/v.1.0.1");

        (await scenario.RunAsync("release", "--yes")).ShouldBe(ExitCodes.SUCCESS);

        var commit = scenario.Git.Remote.Tags["Shop/v.1.0.1"].PeeledTarget.Sha;
        scenario.Git.Repository.Head.Tip.Sha.ShouldBe(commit);
        scenario.Output.ShouldContain($"Released Shop/v.1.0.1 at commit {commit[..7]}.\nThe tag could not be created in this clone. Run 'git tag --force Shop/v.1.0.1 {commit[..7]}'.\n");
        scenario.Errors.ShouldBeEmpty();
    }

    [Fact]
    public async Task Push_WhenGitCannotBeStartedAnyMore_IsStillReleased()
    {
        using var scenario = ReleaseScenario.CreateReleased("fix: a");
        scenario.Processes.BeforeCall = call =>
        {
            if (call.StartsWith("git merge", StringComparison.Ordinal))
            {
                throw new ProcessNotFoundException("git", new InvalidOperationException("not found"));
            }
        };

        (await scenario.RunAsync("release", "--yes")).ShouldBe(ExitCodes.SUCCESS);

        scenario.Output.ShouldContain("Released Shop/v.1.0.1");
        scenario.Output.ShouldContain("The branch 'main' of this clone could not follow.");
        scenario.Errors.ShouldBeEmpty();
    }

    [Fact]
    public async Task Push_GoesToTheGivenRemote()
    {
        using var scenario = ReleaseScenario.CreateReleased("fix: a");
        scenario.Git.Repository.Network.Remotes.Rename("origin", "upstream");

        await scenario.ShouldStopAsync(ExitCodes.ERROR_WRONG_INPUT, "There is no remote 'origin'.", "release", "--yes");
        (await scenario.RunAsync("release", "--yes", "--remote", "upstream")).ShouldBe(ExitCodes.SUCCESS);

        scenario.Git.Remote.Tags["Shop/v.1.0.1"].ShouldNotBeNull();
    }

    [Fact]
    public async Task Push_ReleasesAProjectWithItsOwnVersion()
    {
        using var scenario = new ReleaseScenario();
        scenario.Git.Write("src/Shop/Api/version.json", """{ "version": "0.3.0" }""");
        scenario.Git.Commit("feat: a");
        scenario.Git.Repository.ApplyTag("Shop/Api/v.0.3.0");
        scenario.Git.Write("src/Shop/Api/src/Cart.cs", "// the cart");
        scenario.Git.Commit("fix: repair the cart");
        scenario.Git.Push();

        (await scenario.RunInAsync("src/Shop/Api", "release", "--yes")).ShouldBe(ExitCodes.SUCCESS);

        scenario.Output.ShouldContain("Release of project Shop/Api\n");
        scenario.Git.Remote.Tags["Shop/Api/v.0.3.1"].ShouldNotBeNull();
        scenario.Git.Read("docs/Shop/Api/release-notes/0.3.1.md").ShouldContain("repair the cart");
        scenario.Git.Read("src/Shop/Api/version.json").ShouldContain("0.3.1");
    }

    [Fact]
    public async Task Branch_IsReadyForChangesByHand()
    {
        using var scenario = ReleaseScenario.CreateReleased("feat: add the cart");
        var (git, parent) = (scenario.Git, scenario.Git.Repository.Head.Tip);
        git.Write("src/Shop/new.txt", "new");

        (await scenario.RunAsync("release", "--yes", "--publish", "branch")).ShouldBe(ExitCodes.SUCCESS);

        git.Repository.Head.FriendlyName.ShouldBe("release/Shop/v.1.1.0");
        scenario.ShouldBeReleaseCommit(git.Repository.Head.Tip, parent, "1.1.0");
        git.Repository.Branches["main"].Tip.Sha.ShouldBe(parent.Sha);
        git.Repository.Tags["Shop/v.1.1.0"].ShouldBeNull();
        git.Read(ReleaseScenario.GetNotesPath("1.1.0")).ShouldContain("add the cart");
        git.Repository.RetrieveStatus().ShouldHaveSingleItem().FilePath.ShouldBe("src/Shop/new.txt");
        git.Remote.Branches.ShouldHaveSingleItem().Tip.Sha.ShouldBe(parent.Sha);
        scenario.Processes.Calls.ShouldNotContain(call => call.StartsWith("git push "));
        scenario.Output.ShouldEndWith("\nThe branch release/Shop/v.1.1.0 is ready and checked out. Nothing has been pushed.\n");
    }

    /// <summary>
    /// Git runs the hook after the switch, and ends with its exit code.
    /// </summary>
    [Fact]
    public async Task Branch_IsReadyAlsoWhenAHookFails()
    {
        using var scenario = ReleaseScenario.CreateReleased("fix: a");
        ReleaseScenario.AddHook(scenario.Git.Repository, "post-checkout", "echo no packages for you >&2; exit 3");

        (await scenario.RunAsync("release", "--yes", "--publish", "branch")).ShouldBe(ExitCodes.SUCCESS);

        scenario.Git.Repository.Head.FriendlyName.ShouldBe("release/Shop/v.1.0.1");
        scenario.Output.ShouldContain("  no packages for you\n");
        scenario.Output.ShouldEndWith("\nThe branch release/Shop/v.1.0.1 is ready and checked out. Nothing has been pushed.\n");
        scenario.Errors.ShouldBeEmpty();
    }

    [Fact]
    public async Task Branch_NeedsNoRemote()
    {
        using var scenario = new ReleaseScenario();
        scenario.Git.Repository.ApplyTag("Shop/v.1.0.0");
        scenario.Git.Commit("fix: a");

        (await scenario.RunAsync("release", "--yes", "--publish", "branch")).ShouldBe(ExitCodes.SUCCESS);

        scenario.Git.Repository.Head.FriendlyName.ShouldBe("release/Shop/v.1.0.1");
    }

    [Fact]
    public async Task Pr_PushesOnlyTheReleaseBranch()
    {
        using var scenario = ReleaseScenario.CreateReleased("feat: notify @octocat");
        var (git, parent) = (scenario.Git, scenario.Git.Repository.Head.Tip);
        var (head, files) = (git.Repository.Head.CanonicalName, Directory.GetFiles(git.Path, "*", SearchOption.AllDirectories).Count(IsInWorkingTree));

        (await scenario.RunAsync("release", "--yes", "--publish", "pr")).ShouldBe(ExitCodes.SUCCESS);

        var commit = git.Remote.Branches["release/Shop/v.1.1.0"].Tip;
        scenario.ShouldBeReleaseCommit(git.Repository.Lookup<Commit>(commit.Sha), parent, "1.1.0");
        git.Remote.Branches["main"].Tip.Sha.ShouldBe(parent.Sha);
        git.Remote.Tags["Shop/v.1.1.0"].ShouldBeNull();

        git.Repository.Head.CanonicalName.ShouldBe(head);
        git.Repository.Head.Tip.Sha.ShouldBe(parent.Sha);
        git.Repository.Branches.Count(branch => !branch.IsRemote).ShouldBe(1);
        git.Repository.Tags["Shop/v.1.1.0"].ShouldBeNull();
        git.Repository.RetrieveStatus().IsDirty.ShouldBeFalse();
        Directory.GetFiles(git.Path, "*", SearchOption.AllDirectories).Count(IsInWorkingTree).ShouldBe(files);

        scenario.Output.ShouldContain($"The pull request is open: {ScriptedProcesses.PULL_REQUEST}\n");
        scenario.Output.ShouldEndWith("mrepo release tag Shop/v.1.1.0 --yes\n");

        bool IsInWorkingTree(string file) => !file.StartsWith(Path.Combine(git.Path, ".git"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Pr_HasATitleForASquashAndNoNotes()
    {
        using var scenario = ReleaseScenario.CreateReleased("feat: notify @octocat");

        (await scenario.RunAsync("release", "--yes", "--publish", "pr")).ShouldBe(ExitCodes.SUCCESS);

        var arguments = scenario.Processes.PullRequestArguments;
        arguments.Take(10).ShouldBe([
            "pr", "create",
            "--repo", "https://github.com/demo/shop",
            "--base", "main",
            "--head", "release/Shop/v.1.1.0",
            "--title", "release: release of Shop/v.1.1.0",
        ]);
        arguments[10].ShouldBe("--body");
        arguments[11].ShouldContain("docs/Shop/release-notes/1.1.0.md");
        arguments[11].ShouldContain("mrepo release tag Shop/v.1.1.0 --yes");
        arguments[11].ShouldNotContain("@octocat");
    }

    [Fact]
    public async Task Pr_WhenItCannotBeOpened_SaysWhatIsMissing()
    {
        using var scenario = ReleaseScenario.CreateReleased("fix: a");
        scenario.Processes.PullRequestAnswer = new(1, string.Empty, "GraphQL: Resource not accessible by integration");

        (await scenario.RunAsync("release", "--yes", "--publish", "pr")).ShouldBe(ExitCodes.ERROR_WRONG_INPUT);

        scenario.Git.Remote.Branches["release/Shop/v.1.0.1"].ShouldNotBeNull();
        scenario.Errors.ShouldContain("The branch 'release/Shop/v.1.0.1' is on 'origin', but the pull request is not open.");
        scenario.Errors.ShouldContain("git push origin --delete release/Shop/v.1.0.1");
        scenario.Errors.ShouldContain("Resource not accessible by integration");
    }

    /// <summary>
    /// Ctrl+C, or a pipeline that is cancelled: nobody knows what the remote has got, so the message says where to look.
    /// </summary>
    [Theory]
    [InlineData("push", "Look if it has the tag 'Shop/v.1.0.1'.")]
    [InlineData("pr", "There is no pull request.")]
    public async Task AStopDuringThePush_IsNoSuccess(string publishing, string message)
    {
        using var scenario = ReleaseScenario.CreateReleased("fix: a");
        scenario.Processes.BeforePush = scenario.Stop;

        await scenario.ShouldStopAsync(ExitCodes.WARNING_ABORTED, message, "release", "--yes", "--publish", publishing);

        scenario.Errors.ShouldStartWith("Error: Stopped during the push");
        scenario.Errors.ShouldContain("can be on 'origin' or not");
    }

    /// <summary>
    /// The host ends the process as soon as the handlers of Ctrl+C are done, so one of them has to wait for the message.
    /// </summary>
    [Fact]
    public async Task AStop_WaitsForTheEndOfTheCommand()
    {
        using var scenario = ReleaseScenario.CreateReleased("fix: a");
        var (stop, isWaiting) = (Task.CompletedTask, false);
        scenario.Processes.BeforePush = () =>
        {
            stop = Task.Run(scenario.Stopping.Cancel);
            scenario.Stopping.Token.WaitHandle.WaitOne();
            isWaiting = !stop.Wait(TimeSpan.FromMilliseconds(500));
        };

        (await scenario.RunAsync("release", "--yes")).ShouldBe(ExitCodes.WARNING_ABORTED);

        isWaiting.ShouldBeTrue();
        await stop.WaitAsync(TimeSpan.FromSeconds(5));
    }

    /// <summary>
    /// The release is out, so the end is a success.
    /// </summary>
    [Fact]
    public async Task AStopAfterThePush_IsStillReleased()
    {
        using var scenario = ReleaseScenario.CreateReleased("fix: a");
        scenario.Processes.BeforeCall = StopBefore(scenario, "git merge --ff-only");

        (await scenario.RunAsync("release", "--yes")).ShouldBe(ExitCodes.SUCCESS);

        scenario.Git.Remote.Tags["Shop/v.1.0.1"].ShouldNotBeNull();
        scenario.Git.Repository.Tags["Shop/v.1.0.1"].ShouldNotBeNull();
        scenario.Output.ShouldContain("Released Shop/v.1.0.1");
        scenario.Output.ShouldContain("The branch 'main' of this clone could not follow.");
    }

    [Theory]
    [InlineData("pr", "gh pr create", "Stopped. The branch 'release/Shop/v.1.0.1' is on 'origin', and its pull request can be open or not.")]
    [InlineData("branch", "git switch", "Stopped before the branch release/Shop/v.1.0.1 was ready.")]
    public async Task AStopInTheLastStep_SaysWhereToLook(string publishing, string call, string message)
    {
        using var scenario = ReleaseScenario.CreateReleased("fix: a");
        scenario.Processes.BeforeCall = StopBefore(scenario, call);

        (await scenario.RunAsync("release", "--yes", "--publish", publishing)).ShouldBe(ExitCodes.WARNING_ABORTED);

        scenario.Errors.ShouldContain(message);
        (scenario.Git.Remote.Branches["release/Shop/v.1.0.1"] is not null).ShouldBe(publishing is "pr");
    }

    [Fact]
    public async Task AStopBeforeThePush_ChangesNothing()
    {
        using var scenario = ReleaseScenario.CreateReleased("fix: a");
        scenario.Stop();

        await scenario.ShouldStopAsync(ExitCodes.WARNING_ABORTED, "Stopped. Nothing has changed.", "release", "--yes");
    }

    [Theory]
    [InlineData("push")]
    [InlineData("pr")]
    [InlineData("branch")]
    public async Task DryRun_ChangesNothing(string publishing)
    {
        using var scenario = ReleaseScenario.CreateReleased("feat: add the cart");

        await scenario.ShouldPassAndChangeNothingAsync("release", "--dry-run", "--publish", publishing);

        scenario.Output.ShouldContain("Version:       1.1.0\n");
        scenario.Output.ShouldContain("- add the cart");
        scenario.Output.ShouldEndWith("\nDry run: nothing has been changed.\n");
        scenario.Processes.Calls.ShouldAllBe(call =>
            call.StartsWith("git ls-remote ")
            || call.StartsWith("git remote get-url ")
            || call.StartsWith("git config --get ")
            || call.Contains(" var GIT_")
            || call.StartsWith("gh repo view "));
    }

    [Fact]
    public async Task DryRun_WinsOverYes()
    {
        using var scenario = ReleaseScenario.CreateReleased("feat: a");

        await scenario.ShouldPassAndChangeNothingAsync("release", "-y", "-n");

        scenario.Output.ShouldContain("Dry run");
    }

    /// <summary>
    /// A text of a commit is shown in the log of a pipeline, which reads commands from it.
    /// </summary>
    [Fact]
    public async Task DryRun_ShowsNoCommandForGitHubActions()
    {
        using var scenario = ReleaseScenario.CreateReleased("feat: a ##[error]fake\n\n::set-output name=a::b");

        await scenario.ShouldPassAndChangeNothingAsync("release", "--dry-run");

        scenario.Output.ShouldNotContain("##[");
        scenario.Output.Split('\n').ShouldNotContain(line => line.TrimStart().StartsWith("::"));
    }

    [Fact]
    public async Task InGitHubActions_AnErrorIsAnAnnotation()
    {
        using var scenario = ReleaseScenario.CreateReleased("fix: a");
        var console = ScriptedConsole.CreateWithoutTerminal();

        var exitCode = await MrepoTool.RunAsync(
            scenario.Git,
            ReleaseScenario.SHOP,
            console,
            services => services
                .AddSingleton(Mock.Of<IProcessEnvironment>(environment => environment.GetVariable("GITHUB_ACTIONS") == "true"))
                .AddSingleton<IProcessRunner>(scenario.Processes),
            "release",
            "--yes",
            "--version",
            "0.9");

        exitCode.ShouldBe(ExitCodes.ERROR_WRONG_INPUT);
        console.Output.ShouldContain("::error::The version 0.9.0 is not higher than the last release 1.0.0.");
        console.Errors.ShouldBeEmpty();
    }

    private static Action<string> StopBefore(ReleaseScenario scenario, string start)
    {
        return call =>
        {
            if (call.StartsWith(start, StringComparison.Ordinal))
            {
                scenario.Stop();
            }
        };
    }
}
