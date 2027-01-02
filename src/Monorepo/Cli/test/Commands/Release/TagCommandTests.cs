using _42.Monorepo.Cli.UnitTests.Testing;
using LibGit2Sharp;
using Shouldly;
using Xunit;
using GitCommands = LibGit2Sharp.Commands;

namespace _42.Monorepo.Cli.UnitTests.Commands.Release;

/// <summary>
/// The tag of a merged release, with and without questions.
/// </summary>
[Collection(nameof(MrepoToolCollection))]
public class TagCommandTests
{
    private const string TAG = "Shop/v.1.1.0";
    private const string MESSAGE = $"release: release of {TAG}";

    [Theory]
    [InlineData(MESSAGE)]
    [InlineData($"{MESSAGE} (#12)")]
    [InlineData($"{MESSAGE}\n\nReleases it.\n\nCo-authored-by: Somebody <a@example.com>")]
    public async Task Yes_TagsTheReleaseCommitAndPushesTheTag(string message)
    {
        using var scenario = ReleaseScenario.CreateReleased(message, "fix: after the release");
        var commit = scenario.Git.Repository.Lookup<Commit>("HEAD~1");

        (await scenario.RunAsync("release", "tag", "--yes")).ShouldBe(ExitCodes.SUCCESS);

        ShouldBeTagged(scenario, commit);
        scenario.Output.ShouldBe($"Pushing to 'origin'...\nTagged commit {commit.Sha[..7]} as {TAG} on 'origin'.\n");
        scenario.Errors.ShouldBeEmpty();
    }

    /// <summary>
    /// The tag is on the remote, so nothing that happens in the clone is a failure.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Yes_WhenTheCloneChangesDuringThePush_IsStillTagged(bool isLocked)
    {
        using var scenario = ReleaseScenario.CreateReleased(MESSAGE);
        var id = scenario.Git.Repository.Head.Tip.Sha[..7];
        scenario.Processes.AfterPush = () => (isLocked ? (Action<string>)scenario.LockTag : scenario.FetchTag)(TAG);

        (await scenario.RunAsync("release", "tag", "--yes")).ShouldBe(ExitCodes.SUCCESS);

        scenario.Git.Remote.Tags[TAG].ShouldNotBeNull();
        scenario.Output.ShouldStartWith($"Pushing to 'origin'...\nTagged commit {id} as {TAG} on 'origin'.\n");
        scenario.Output.Contains($"The tag could not be created in this clone. Run 'git tag --force {TAG} {id}'.\n").ShouldBe(isLocked);
        scenario.Errors.ShouldBeEmpty();
    }

    /// <summary>
    /// The whole way with a pull request: the release, a merge as GitHub does it, and the tag.
    /// </summary>
    [Theory]
    [InlineData("merge")]
    [InlineData("rebase")]
    [InlineData("squash")]
    public async Task Yes_AfterThePullRequestOfARelease(string way)
    {
        using var scenario = ReleaseScenario.CreateReleased("feat: a");
        (await scenario.RunAsync("release", "--yes", "--publish", "pr")).ShouldBe(ExitCodes.SUCCESS);
        var release = scenario.Git.Remote.Branches[$"release/{TAG}"].Tip;
        scenario.Git.Commit("fix: in the meantime");
        scenario.Git.Push();

        var repository = scenario.Git.Repository;
        var signature = new Signature("GitHub", "noreply@github.com", DateTimeOffset.UnixEpoch.AddYears(60));
        var source = repository.Lookup<Commit>(release.Sha);
        var target = repository.Head.Tip;
        var tree = repository.ObjectDatabase.MergeCommits(target, source, new MergeTreeOptions()).Tree;
        var merged = way switch
        {
            "merge" => repository.ObjectDatabase.CreateCommit(signature, signature, $"Merge pull request #7 from demo/release/{TAG}\n\n{MESSAGE}", tree, [target, source], false),
            "rebase" => repository.ObjectDatabase.CreateCommit(source.Author, signature, source.Message, tree, [target], false),
            _ => repository.ObjectDatabase.CreateCommit(signature, signature, $"{MESSAGE} (#7)", tree, [target], false),
        };
        repository.Reset(ResetMode.Hard, merged);
        scenario.Git.Push();

        (await scenario.RunAsync("release", "tag", TAG, "--yes")).ShouldBe(ExitCodes.SUCCESS);

        ShouldBeTagged(scenario, way is "merge" ? source : merged);
        scenario.Git.Repository.Head.Tip.Sha.ShouldBe(merged.Sha);

        // The next release starts at the tag. Only a merge commit shows that the fix is not a part of the release.
        (await scenario.RunAsync("release", "--dry-run")).ShouldBe(way is "merge" ? ExitCodes.SUCCESS : ExitCodes.WARNING_NO_WORK_NEEDED);
        scenario.Output.Contains("Version:       1.1.1\n").ShouldBe(way is "merge");
    }

    [Fact]
    public async Task Yes_IsNothingToDoForTheSecondTime()
    {
        using var scenario = ReleaseScenario.CreateReleased(MESSAGE);
        (await scenario.RunAsync("release", "tag", "--yes")).ShouldBe(ExitCodes.SUCCESS);

        await scenario.ShouldStopAsync(ExitCodes.WARNING_NO_WORK_NEEDED, $"Nothing to tag: '{TAG}' is already on 'origin'.", "release", "tag", "--yes");
        await scenario.ShouldStopAsync(ExitCodes.WARNING_NO_WORK_NEEDED, $"Nothing to tag: '{TAG}' is already on 'origin'.", "release", "tag", TAG, "-n");
    }

    /// <summary>
    /// Somebody has created the tag by hand, as an object with a message of its own.
    /// </summary>
    [Fact]
    public async Task Yes_KnowsAnAnnotatedTag()
    {
        using var scenario = ReleaseScenario.CreateReleased(MESSAGE);
        scenario.Git.Repository.ApplyTag(TAG, new Signature("Test", "test@example.com", DateTimeOffset.UnixEpoch), "the release");
        scenario.Git.Push();

        await scenario.ShouldStopAsync(ExitCodes.WARNING_NO_WORK_NEEDED, "Nothing to tag", "release", "tag", "--yes");
    }

    [Fact]
    public async Task Yes_PushesATagThatIsOnlyInTheClone()
    {
        using var scenario = ReleaseScenario.CreateReleased(MESSAGE);
        scenario.Git.Repository.ApplyTag(TAG);

        (await scenario.RunAsync("release", "tag", "--yes")).ShouldBe(ExitCodes.SUCCESS);

        ShouldBeTagged(scenario, scenario.Git.Repository.Head.Tip);
    }

    /// <summary>
    /// The tag has a message, so it must not get to the remote as another tag with the same name.
    /// </summary>
    [Fact]
    public async Task Yes_PushesAnAnnotatedTagAsItIs()
    {
        using var scenario = ReleaseScenario.CreateReleased(MESSAGE);
        var tag = scenario.Git.Repository.ApplyTag(TAG, new Signature("Test", "test@example.com", DateTimeOffset.UnixEpoch), "the release");

        (await scenario.RunAsync("release", "tag", "--yes")).ShouldBe(ExitCodes.SUCCESS);

        var remoteTag = scenario.Git.Remote.Tags[TAG];
        remoteTag.IsAnnotated.ShouldBeTrue();
        remoteTag.Annotation.Sha.ShouldBe(tag.Annotation.Sha);
        remoteTag.PeeledTarget.Sha.ShouldBe(scenario.Git.Repository.Head.Tip.Sha);
    }

    /// <summary>
    /// The options are the same ones, so both places have to mean the same.
    /// </summary>
    [Fact]
    public async Task TheOptionsBeforeTheName_Count()
    {
        using var scenario = ReleaseScenario.CreateReleased(MESSAGE);

        await scenario.ShouldPassAndChangeNothingAsync("release", "--dry-run", "tag");
        scenario.Output.ShouldContain($"would get the tag {TAG}");
        await scenario.ShouldPassAndChangeNothingAsync("release", "--dry-run", "tag", "--yes");
        await scenario.ShouldStopAsync(ExitCodes.ERROR_WRONG_INPUT, "There is no remote 'upstream'.", "release", "--yes", "--remote", "upstream", "tag");
        await scenario.ShouldStopAsync(ExitCodes.ERROR_WRONG_INPUT, "Add --yes", "release", "--remote", "origin", "tag");
        await scenario.ShouldStopAsync(
            ExitCodes.ERROR_WRONG_INPUT, "--version and --publish are only for 'mrepo release'.", "release", "--version", "1.1.0", "tag", "--yes");
        await scenario.ShouldStopAsync(
            ExitCodes.ERROR_WRONG_INPUT, "--version and --publish are only for 'mrepo release'.", "release", "--yes", "--publish", "pr", "tag");

        (await scenario.RunAsync("release", "--yes", "tag")).ShouldBe(ExitCodes.SUCCESS);

        ShouldBeTagged(scenario, scenario.Git.Repository.Head.Tip);
    }

    [Fact]
    public async Task Yes_ToARemoteWithTwoRepositories_IsRefused()
    {
        using var scenario = ReleaseScenario.CreateReleased(MESSAGE);
        scenario.AddMirror();

        await scenario.ShouldStopAsync(ExitCodes.ERROR_WRONG_INPUT, "The remote 'origin' is pushed to 2 repositories", "release", "tag", "--yes");
    }

    [Fact]
    public async Task AStopDuringThePush_IsNoSuccess()
    {
        using var scenario = ReleaseScenario.CreateReleased(MESSAGE);
        scenario.Processes.BeforePush = scenario.Stop;

        await scenario.ShouldStopAsync(ExitCodes.WARNING_ABORTED, $"Stopped during the push, so the tag '{TAG}' can be on 'origin' or not.", "release", "tag", "--yes");
    }

    [Theory]
    [InlineData(true, "is already at another commit in this clone")]
    [InlineData(false, $"because '{TAG}' is already on 'origin' at commit")]
    public async Task Yes_NeverMovesATag(bool isInClone, string message)
    {
        using var scenario = ReleaseScenario.CreateReleased(MESSAGE);
        (isInClone ? scenario.Git.Repository : scenario.Git.Remote).Tags.Add(TAG, scenario.Git.Repository.Lookup<Commit>("HEAD~1").Sha);

        await scenario.ShouldStopAsync(ExitCodes.ERROR_WRONG_INPUT, message, "release", "tag", "--yes");
    }

    /// <summary>
    /// The second release is merged before the first one has its tag.
    /// </summary>
    [Fact]
    public async Task Yes_TagsTheRequestedRelease()
    {
        using var scenario = ReleaseScenario.CreateReleased(MESSAGE, "fix: a", "release: release of Shop/Api/v.3.0.0");
        var commit = scenario.Git.Repository.Lookup<Commit>("HEAD~2");

        (await scenario.RunAsync("release", "tag", TAG, "--yes")).ShouldBe(ExitCodes.SUCCESS);

        ShouldBeTagged(scenario, commit);
        scenario.Git.Remote.Tags["Shop/Api/v.3.0.0"].ShouldBeNull();
    }

    /// <summary>
    /// Two releases are merged shortly after each other, and the pipeline of the first one sees both of them.
    /// </summary>
    [Fact]
    public async Task Yes_NamesTheOtherReleasesWithoutATag()
    {
        using var scenario = ReleaseScenario.CreateReleased(
            "release: release of Shop/v.0.9.0", "release: release of Shop/Api/v.3.0.0", "release: release of v.2.0.0", MESSAGE);
        var (api, root) = (scenario.Git.Repository.Lookup<Commit>("HEAD~2").Sha[..7], scenario.Git.Repository.Lookup<Commit>("HEAD~1").Sha[..7]);
        var expected = $"""
            Warning: These releases have no tag yet. Create each one with 'mrepo release tag <tag> --yes':
              - v.2.0.0 (commit {root})
              - Shop/Api/v.3.0.0 (commit {api})

            """.ReplaceLineEndings("\n");

        (await scenario.RunAsync("release", "tag", "--yes")).ShouldBe(ExitCodes.SUCCESS);
        scenario.Errors.ShouldBe(expected);

        (await scenario.RunAsync("release", "tag", "--yes")).ShouldBe(ExitCodes.WARNING_NO_WORK_NEEDED);
        scenario.Errors.ShouldBe(expected);

        (await scenario.RunAsync("release", "tag", "v.2.0.0", "--yes")).ShouldBe(ExitCodes.SUCCESS);
        scenario.Errors.ShouldBeEmpty();
        (await scenario.RunAsync("release", "tag", "Shop/Api/v.3.0.0", "--yes")).ShouldBe(ExitCodes.SUCCESS);

        (await scenario.RunAsync("release", "tag", "--yes")).ShouldBe(ExitCodes.WARNING_NO_WORK_NEEDED);
        scenario.Errors.ShouldBeEmpty();
    }

    /// <summary>
    /// The beta is in another branch, so it does not say that the releases of this branch have their tags.
    /// </summary>
    [Fact]
    public async Task Yes_NamesTheOtherReleasesAlsoWithAHigherTagInAnotherBranch()
    {
        using var scenario = ReleaseScenario.CreateReleased("fix: a");
        var repository = scenario.Git.Repository;
        GitCommands.Checkout(repository, repository.CreateBranch("next"));
        scenario.Git.Commit("release: release of Shop/v.2.0.0-beta.1");
        repository.ApplyTag("Shop/v.2.0.0-beta.1");
        GitCommands.Checkout(repository, repository.Branches["main"]);
        scenario.Git.Commit(MESSAGE);
        scenario.Git.Commit("release: release of Shop/Api/v.1.0.0");
        scenario.Git.Push();

        (await scenario.RunAsync("release", "tag", "--yes")).ShouldBe(ExitCodes.SUCCESS);

        scenario.Git.Remote.Tags["Shop/Api/v.1.0.0"].ShouldNotBeNull();
        scenario.Errors.ShouldContain($"\n  - {TAG} (commit ");
    }

    /// <summary>
    /// Two pull requests of releases are open, and the older one is squashed as the last one. With the version '1.0' there is no
    /// conflict, because only the release 1.1.0 changes the file. The commit of 1.0.1 has the feature of 1.1.0 too.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Yes_ForAReleaseAfterAHigherOne_Fails(bool hasHigherTag)
    {
        using var scenario = ReleaseScenario.CreateReleasedAs("1.0", "fix: a", "feat: b", MESSAGE);
        var repository = scenario.Git.Repository;

        if (hasHigherTag)
        {
            (await scenario.RunAsync("release", "tag", "--yes")).ShouldBe(ExitCodes.SUCCESS);
        }

        scenario.Git.Commit("release: release of Shop/v.1.0.1 (#7)");
        scenario.Git.Push();
        var (id, higherId) = (repository.Head.Tip.Sha[..7], repository.Lookup<Commit>("HEAD~1").Sha[..7]);
        var message = $"The release Shop/v.1.0.1 cannot have a tag. Its commit {id} comes after the higher release {TAG} (commit {higherId}), so it has the changes of that one too. Take one of them back: revert its commit, and delete its tag when it has one.";

        await scenario.ShouldStopAsync(ExitCodes.ERROR_WRONG_INPUT, message, "release", "tag", "--yes");
        await scenario.ShouldStopAsync(ExitCodes.ERROR_WRONG_INPUT, message, "release", "tag", "Shop/v.1.0.1", "--dry-run");

        scenario.Git.Commit($"Revert it\n\nThis reverts commit {repository.Head.Tip.Sha}.");
        scenario.Git.Push();
        (await scenario.RunAsync("release", "tag", "--yes")).ShouldBe(hasHigherTag ? ExitCodes.WARNING_NO_WORK_NEEDED : ExitCodes.SUCCESS);
        scenario.Git.Remote.Tags[TAG].ShouldNotBeNull();
    }

    /// <summary>
    /// The branch of the beta was rebased, so the tag is at a commit that this branch does not have, and the beta does not count.
    /// </summary>
    [Fact]
    public async Task Yes_ForAReleaseAfterARebasedBeta_Works()
    {
        using var scenario = ReleaseScenario.CreateReleased();
        var repository = scenario.Git.Repository;
        GitCommands.Checkout(repository, repository.CreateBranch("next"));
        scenario.Git.Commit("release: release of Shop/v.2.0.0-beta.1");
        repository.ApplyTag("Shop/v.2.0.0-beta.1");
        GitCommands.Checkout(repository, repository.Branches["main"]);
        scenario.Git.Commit("release: release of Shop/v.2.0.0-beta.1");
        scenario.Git.Commit(MESSAGE);
        scenario.Git.Push();

        (await scenario.RunAsync("release", "tag", "--yes")).ShouldBe(ExitCodes.SUCCESS);

        ShouldBeTagged(scenario, repository.Head.Tip);
    }

    /// <summary>
    /// A fix of the old version is merged, and its release commit knows nothing about the higher one.
    /// </summary>
    [Fact]
    public async Task Yes_ForALowerReleaseOfAnotherBranch_Works()
    {
        using var scenario = ReleaseScenario.CreateReleased();
        var repository = scenario.Git.Repository;
        var start = repository.Head.Tip;
        scenario.Git.Commit("release: release of Shop/v.2.0.0");
        var target = repository.Head.Tip;
        repository.ApplyTag("Shop/v.2.0.0");
        GitCommands.Checkout(repository, repository.CreateBranch("hotfix", start));
        scenario.Git.Commit("release: release of Shop/v.1.0.1");
        var release = repository.Head.Tip;
        GitCommands.Checkout(repository, repository.Branches["main"]);
        var tree = repository.ObjectDatabase.MergeCommits(target, release, new MergeTreeOptions()).Tree;
        repository.Reset(
            ResetMode.Hard, repository.ObjectDatabase.CreateCommit(release.Author, release.Committer, "Merge branch 'hotfix'", tree, [target, release], prettifyMessage: false));
        scenario.Git.Push();

        (await scenario.RunAsync("release", "tag", "--yes")).ShouldBe(ExitCodes.SUCCESS);

        scenario.Git.Remote.Tags["Shop/v.1.0.1"].PeeledTarget.Sha.ShouldBe(release.Sha);
    }

    [Theory]
    [InlineData("Shop")]
    [InlineData("Shop/v.1.1.0/x")]
    public async Task Yes_WithATagInTheWay_IsRefused(string tag)
    {
        using var scenario = ReleaseScenario.CreateReleased(MESSAGE);
        scenario.Git.Repository.Tags.Remove("Shop/v.1.0.0");
        scenario.Git.Repository.ApplyTag(tag);
        var message = $"The tag '{TAG}' cannot be created, because '{tag}' exists in this clone.";

        await scenario.ShouldStopAsync(ExitCodes.ERROR_WRONG_INPUT, message, "release", "tag", "--yes");
        await scenario.ShouldStopAsync(ExitCodes.ERROR_WRONG_INPUT, message, "release", "tag", "--dry-run");
    }

    /// <summary>
    /// The remote is fetched from one repository and pushed to another one, so only the second one says what is there.
    /// </summary>
    [Fact]
    public async Task Yes_LooksAtTheRepositoryOfThePush()
    {
        using var scenario = ReleaseScenario.CreateReleased(MESSAGE);
        using var fork = scenario.PushToFork();
        scenario.Git.Remote.Tags.Add(TAG, scenario.Git.Repository.Head.Tip.Sha);

        (await scenario.RunAsync("release", "tag", "--yes")).ShouldBe(ExitCodes.SUCCESS);

        fork.Tags[TAG].Target.Sha.ShouldBe(scenario.Git.Repository.Head.Tip.Sha);
        await scenario.ShouldStopAsync(ExitCodes.WARNING_NO_WORK_NEEDED, "Nothing to tag", "release", "tag", "--yes");
    }

    [Theory]
    [InlineData]
    [InlineData("--yes")]
    public async Task AShallowClone_IsRefused(params string[] arguments)
    {
        using var scenario = ReleaseScenario.CreateReleased(MESSAGE, "fix: a");
        scenario.MakeShallow();

        (await scenario.RunAsync(["release", "tag", .. arguments])).ShouldBe(ExitCodes.ERROR_WRONG_INPUT);

        scenario.Errors.ShouldContain("'fetch-depth: 0' of actions/checkout");
    }

    [Theory]
    [InlineData("Shop/v.9.0.0")]
    [InlineData("shop/v.1.1.0")]
    public async Task Yes_ForARequestedReleaseThatIsNotThere_Fails(string tag)
    {
        using var scenario = ReleaseScenario.CreateReleased(MESSAGE);

        await scenario.ShouldStopAsync(ExitCodes.ERROR_WRONG_INPUT, $"There is no release commit for '{tag}' in 'main'", "release", "tag", tag, "--yes");
    }

    [Fact]
    public async Task Yes_WithoutAnyRelease_IsNothingToDo()
    {
        using var scenario = ReleaseScenario.CreateReleased("fix: a", "release: 2.0", "release: release of everything");

        await scenario.ShouldStopAsync(ExitCodes.WARNING_NO_WORK_NEEDED, "Nothing to tag: there is no release commit in 'main'.", "release", "tag", "--yes");
    }

    [Fact]
    public async Task Yes_DoesNotTagAReleaseThatWasReverted()
    {
        using var scenario = ReleaseScenario.CreateReleased(MESSAGE);
        scenario.Git.Commit($"Revert \"{MESSAGE}\"\n\nThis reverts commit {scenario.Git.Repository.Head.Tip.Sha}.");
        scenario.Git.Push();

        await scenario.ShouldStopAsync(ExitCodes.WARNING_NO_WORK_NEEDED, "Nothing to tag", "release", "tag", "--yes");
        await scenario.ShouldStopAsync(ExitCodes.ERROR_WRONG_INPUT, "or it was reverted", "release", "tag", TAG, "--yes");
    }

    [Fact]
    public async Task Yes_ForAReleaseThatIsNotPushed_Fails()
    {
        using var scenario = ReleaseScenario.CreateReleased("fix: a");
        scenario.Git.Commit(MESSAGE);

        await scenario.ShouldStopAsync(ExitCodes.ERROR_WRONG_INPUT, "is not in 'main' on 'origin'. Merge or push it first.", "release", "tag", "--yes");
    }

    /// <summary>
    /// The branch goes on while the pipeline runs, and that does not change the release.
    /// </summary>
    [Fact]
    public async Task Yes_WorksWhenTheRemoteIsAhead()
    {
        using var scenario = ReleaseScenario.CreateReleased(MESSAGE, "fix: a");
        scenario.Git.Repository.Reset(ResetMode.Hard, "HEAD~1");

        (await scenario.RunAsync("release", "tag", "--yes")).ShouldBe(ExitCodes.SUCCESS);

        ShouldBeTagged(scenario, scenario.Git.Repository.Head.Tip);
    }

    /// <summary>
    /// The clone does not know the last commit of the remote, and only the history of that one says if the release is merged.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Yes_ReadsTheHistoryOfTheRemote(bool isReleaseThere)
    {
        using var scenario = ReleaseScenario.CreateReleased("fix: a", MESSAGE);
        var (git, release) = (scenario.Git, scenario.Git.Remote.Branches["main"].Tip);
        ReleaseScenario.CommitTo(git.Remote, isReleaseThere ? release : release.Parents.Single());

        if (isReleaseThere)
        {
            await scenario.ShouldPassAndChangeNothingAsync("release", "tag", "--dry-run");
            (await scenario.RunAsync("release", "tag", "--yes")).ShouldBe(ExitCodes.SUCCESS);
            ShouldBeTagged(scenario, git.Repository.Head.Tip);
        }
        else
        {
            await scenario.ShouldStopAsync(ExitCodes.ERROR_WRONG_INPUT, "is not in 'main' on 'origin'. Merge or push it first.", "release", "tag", "--yes");
        }
    }

    [Fact]
    public async Task Yes_ForAForkWithoutTheRelease_Fails()
    {
        using var scenario = ReleaseScenario.CreateReleased("fix: a", MESSAGE);
        using var fork = scenario.PushToFork();
        ReleaseScenario.CommitTo(fork, fork.Branches["main"].Tip.Parents.Single());

        await scenario.ShouldStopAsync(ExitCodes.ERROR_WRONG_INPUT, "is not in 'main' on 'origin'.", "release", "tag", "--yes");

        fork.Tags[TAG].ShouldBeNull();
    }

    /// <summary>
    /// The remote has taken the tag and only the answer is lost, or nobody can say it.
    /// </summary>
    [Fact]
    public async Task Yes_WhenTheConnectionBreaks()
    {
        using var scenario = ReleaseScenario.CreateReleased(MESSAGE);
        var url = scenario.Git.Repository.Network.Remotes["origin"].Url;
        scenario.Processes.BeforePush = scenario.LoseRemote;

        await scenario.ShouldStopAsync(ExitCodes.ERROR_WRONG_INPUT, $"so the tag '{TAG}' can be there or not.", "release", "tag", "--yes");

        scenario.Git.Repository.Network.Remotes.Update("origin", remote => remote.Url = url);
        scenario.Processes.BeforePush = () => { };
        scenario.Processes.IsAnswerOfPushLost = true;

        (await scenario.RunAsync("release", "tag", "--yes")).ShouldBe(ExitCodes.SUCCESS);

        ShouldBeTagged(scenario, scenario.Git.Repository.Head.Tip);
    }

    [Fact]
    public async Task Yes_InAnotherBranch_IsTheWrongPlace()
    {
        using var scenario = ReleaseScenario.CreateReleased(MESSAGE);
        GitCommands.Checkout(scenario.Git.Repository, scenario.Git.Repository.CreateBranch("topic"));

        await scenario.ShouldStopAsync(ExitCodes.ERROR_WRONG_PLACE, "The branch 'topic' is not one to release from.", "release", "tag", "--yes");
    }

    [Fact]
    public async Task Yes_WhenThePushIsRefused_ChangesNothing()
    {
        using var scenario = ReleaseScenario.CreateReleased(MESSAGE);
        scenario.AddHook("pre-receive", "echo 'tags are protected' >&2; exit 1");

        await scenario.ShouldStopAsync(ExitCodes.ERROR_WRONG_INPUT, $"The tag '{TAG}' could not be pushed to 'origin'. Nothing has changed.", "release", "tag", "--yes");

        scenario.Errors.ShouldContain("tags are protected");
    }

    [Fact]
    public async Task DryRun_ShowsTheTagAndChangesNothing()
    {
        using var scenario = ReleaseScenario.CreateReleased(MESSAGE);

        await scenario.ShouldPassAndChangeNothingAsync("release", "tag", "--dry-run");

        scenario.Output.ShouldContain($"would get the tag {TAG}, here and on 'origin'.\n");
    }

    [Theory]
    [InlineData(TAG)]
    [InlineData("--remote", "upstream")]
    public async Task WithQuestions_TheAnswersOfAPipelineAreRefused(params string[] arguments)
    {
        using var scenario = ReleaseScenario.CreateReleased(MESSAGE);

        await scenario.ShouldStopAsync(ExitCodes.ERROR_WRONG_INPUT, "Add --yes", ["release", "tag", .. arguments]);
    }

    [Fact]
    public async Task WithQuestions_TagsTheLastCommitWithoutAPush()
    {
        using var scenario = ReleaseScenario.CreateReleased($"{MESSAGE} (#12)");
        var console = new ScriptedConsole();

        (await MrepoTool.RunAsync(scenario.Git, ".", console, "release", "tag")).ShouldBe(ExitCodes.SUCCESS);

        scenario.Git.Repository.Tags[TAG].Target.Sha.ShouldBe(scenario.Git.Repository.Head.Tip.Sha);
        scenario.Git.Remote.Tags[TAG].ShouldBeNull();
        console.Output.ShouldContain($"git push origin {TAG}");
    }

    [Theory]
    [InlineData("y", "HEAD~1")]
    [InlineData("n", "HEAD")]
    public async Task WithQuestions_AsksWhenTheReleaseIsNotTheLastCommit(string answer, string expected)
    {
        using var scenario = ReleaseScenario.CreateReleased(MESSAGE, "fix: a");
        var console = new ScriptedConsole(("Do you want to tag the release commit", answer));

        (await MrepoTool.RunAsync(scenario.Git, ".", console, "release", "tag")).ShouldBe(ExitCodes.SUCCESS);

        scenario.Git.Repository.Tags[TAG].Target.Sha.ShouldBe(scenario.Git.Repository.Lookup<Commit>(expected).Sha);
    }

    [Fact]
    public async Task WithQuestions_WithoutATerminal_StopsBeforeTheQuestion()
    {
        using var scenario = ReleaseScenario.CreateReleased(MESSAGE, "fix: a");

        await scenario.ShouldStopAsync(ExitCodes.ERROR_WRONG_INPUT, "there is no terminal", "release", "tag");
    }

    [Theory]
    [InlineData("release: 2.0")]
    [InlineData("release:")]
    [InlineData("release: release of a new world")]
    public async Task WithQuestions_AnotherCommitThatStartsWithRelease_IsNoRelease(string message)
    {
        using var scenario = ReleaseScenario.CreateReleased(message);
        var console = new ScriptedConsole();

        (await MrepoTool.RunAsync(scenario.Git, ".", console, "release", "tag")).ShouldBe(ExitCodes.ERROR_WRONG_PLACE);

        console.Output.ShouldContain("No release commit has been found.");
    }

    private static void ShouldBeTagged(ReleaseScenario scenario, Commit commit)
    {
        scenario.Git.Repository.Tags[TAG].PeeledTarget.Sha.ShouldBe(commit.Sha);
        scenario.Git.Remote.Tags[TAG].PeeledTarget.Sha.ShouldBe(commit.Sha);
    }
}
