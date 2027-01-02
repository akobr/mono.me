using _42.Monorepo.Cli.UnitTests.Testing;
using LibGit2Sharp;
using Shouldly;
using Xunit;
using GitCommands = LibGit2Sharp.Commands;

namespace _42.Monorepo.Cli.UnitTests.Commands.Release;

/// <summary>
/// The version of a release without questions: calculated, given, or refused because a person has to decide.
/// </summary>
[Collection(nameof(MrepoToolCollection))]
public class UnattendedReleaseVersionTests
{
    [Theory]
    [InlineData(new string[0], "Nothing to release: no commit has changed 'src/Shop' since 1.0.0.")]
    [InlineData(new[] { "docs: a" }, "Nothing to release: the changes of 'src/Shop' since 1.0.0 do not affect the version (1 harmless, 0 unknown).")]
    [InlineData(new[] { "docs: a", "something", "wip: b" }, "Nothing to release: the changes of 'src/Shop' since 1.0.0 do not affect the version (1 harmless, 2 unknown).")]
    public async Task NothingImportant_IsNothingToDo(string[] changes, string message)
    {
        using var scenario = ReleaseScenario.CreateReleased(changes);

        await scenario.ShouldStopAsync(ExitCodes.WARNING_NO_WORK_NEEDED, message, "release", "--yes");
        await scenario.ShouldStopAsync(ExitCodes.WARNING_NO_WORK_NEEDED, message, "release", "--dry-run");

        scenario.Errors.ShouldBeEmpty();
    }

    [Fact]
    public async Task OnlyUnknownChanges_NeedAVersion()
    {
        using var scenario = ReleaseScenario.CreateReleased("something", "wip: b");

        await scenario.ShouldStopAsync(
            ExitCodes.ERROR_WRONG_INPUT,
            "All changes of 'src/Shop' since 1.0.0 are unknown (2), so the next version cannot be calculated. Say it with --version.",
            "release",
            "--yes");
    }

    /// <summary>
    /// The merge commit of a release pull request comes after the tag, and its message says no kind of change.
    /// </summary>
    [Theory]
    [InlineData(false, ExitCodes.WARNING_NO_WORK_NEEDED, "Nothing to release: no commit has changed 'src/Shop' since 1.1.0.")]
    [InlineData(true, ExitCodes.ERROR_WRONG_INPUT, "All changes of 'src/Shop' since 1.1.0 are unknown (1)")]
    public async Task OnlyAMerge_IsNothingToDo(bool hasOwnChange, int exitCode, string message)
    {
        using var scenario = ReleaseScenario.CreateReleased("feat: a");
        var repository = scenario.Git.Repository;
        var target = repository.Head.Tip;
        scenario.Git.Commit("release: release of Shop/v.1.1.0");
        var release = repository.Head.Tip;
        scenario.Git.Commit("something");
        var tree = (hasOwnChange ? repository.Head.Tip : release).Tree;
        var merge = repository.ObjectDatabase.CreateCommit(
            release.Author, release.Committer, "Merge pull request #7 from demo/release/Shop/v.1.1.0", tree, [target, release], prettifyMessage: false);
        repository.Reset(ResetMode.Hard, merge);
        repository.Tags.Add("Shop/v.1.1.0", release);
        scenario.Git.Push();

        await scenario.ShouldStopAsync(exitCode, message, "release", "--yes");
    }

    /// <summary>
    /// The project in the workstead was released while the pull request was open. Its files are in the folder of the workstead too,
    /// so the folder after the merge is not the one of any parent, but nobody has changed it in the merge.
    /// </summary>
    [Theory]
    [InlineData(false, ExitCodes.WARNING_NO_WORK_NEEDED, "Nothing to release")]
    [InlineData(true, ExitCodes.ERROR_WRONG_INPUT, "All changes of 'src/Shop' since 1.1.0 are unknown (1)")]
    public async Task AMergeThatMixesBothSides_IsNothingToDo(bool hasOwnChange, int exitCode, string message)
    {
        using var scenario = ReleaseScenario.CreateReleased("feat: a");
        var repository = scenario.Git.Repository;
        var start = repository.Head.Tip;
        scenario.Git.Commit("release: release of Shop/v.1.1.0");
        var release = repository.Head.Tip;
        repository.Tags.Add("Shop/v.1.1.0", release);
        repository.Reset(ResetMode.Hard, start);
        scenario.Git.Write("src/Shop/Api/version.json", """{ "version": "0.3.0" }""");
        scenario.Git.Commit("release: release of Shop/Api/v.0.3.0");
        var target = repository.Head.Tip;
        repository.Tags.Add("Shop/Api/v.0.3.0", target);

        var tree = repository.ObjectDatabase.MergeCommits(target, release, new MergeTreeOptions()).Tree;

        if (hasOwnChange)
        {
            using var content = new MemoryStream("by hand"u8.ToArray());
            var definition = TreeDefinition.From(tree);
            definition.Add("src/Shop/by-hand.txt", repository.ObjectDatabase.CreateBlob(content), Mode.NonExecutableFile);
            tree = repository.ObjectDatabase.CreateTree(definition);
        }

        var merge = repository.ObjectDatabase.CreateCommit(
            release.Author, release.Committer, "Merge pull request #7 from demo/release/Shop/v.1.1.0", tree, [target, release], prettifyMessage: false);
        repository.Reset(ResetMode.Hard, merge);
        scenario.Git.Push();

        await scenario.ShouldStopAsync(exitCode, message, "release", "--yes");
    }

    /// <summary>
    /// The fix was released as 1.0.1 from the branch for the old version. It is in no release of this branch, and only the merge
    /// shows it.
    /// </summary>
    [Fact]
    public async Task AMergedFixThatAnotherBranchHasReleased_NeedsAVersion()
    {
        using var scenario = ReleaseScenario.CreateReleased();
        var repository = scenario.Git.Repository;
        var start = repository.Head.Tip;
        scenario.Git.Commit("feat!: a");
        scenario.Git.Commit("release: release of Shop/v.2.0.0");
        var target = repository.Head.Tip;
        repository.ApplyTag("Shop/v.2.0.0");
        GitCommands.Checkout(repository, repository.CreateBranch("support", start));
        scenario.Git.Commit("fix: b");
        var fix = repository.Head.Tip;
        scenario.Git.Commit("release: release of Shop/v.1.0.1");
        repository.ApplyTag("Shop/v.1.0.1");
        GitCommands.Checkout(repository, repository.Branches["main"]);
        var tree = repository.ObjectDatabase.MergeCommits(target, fix, new MergeTreeOptions()).Tree;
        repository.Reset(
            ResetMode.Hard, repository.ObjectDatabase.CreateCommit(fix.Author, fix.Committer, "Merge branch 'hotfix'", tree, [target, fix], prettifyMessage: false));
        scenario.Git.Push();

        await scenario.ShouldStopAsync(ExitCodes.ERROR_WRONG_INPUT, "All changes of 'src/Shop' since 2.0.0 are unknown (1)", "release", "--yes");
    }

    [Fact]
    public async Task TheFirstRelease_NeedsAVersion()
    {
        using var scenario = new ReleaseScenario("1.0");
        scenario.Git.Push();

        await scenario.ShouldStopAsync(
            ExitCodes.ERROR_WRONG_INPUT, "'src/Shop' has no release yet. Say its first version, for example: --version 1.0\n", "release", "--yes");

        (await scenario.RunAsync("release", "--yes", "--version", "1.0")).ShouldBe(ExitCodes.SUCCESS);

        scenario.Output.ShouldContain("Last release:  none\n");
        scenario.Git.Remote.Tags["Shop/v.1.0.0"].ShouldNotBeNull();
        scenario.Git.Read(ReleaseScenario.VERSION_FILE).ShouldContain("\"1.0\"");
    }

    [Theory]
    [InlineData("feat: a", "2.0.0")]
    [InlineData("feat!: a", "2.0.0")]
    public async Task AChangeAfterAPrerelease_NeedsAVersion(string change, string finalVersion)
    {
        using var scenario = ReleaseScenario.CreateReleasedAs("2.0.0-beta.1", change);

        await scenario.ShouldStopAsync(ExitCodes.ERROR_WRONG_INPUT, $"Use '--version {finalVersion}' for the final version", "release", "--yes");

        await scenario.ShouldPassAndChangeNothingAsync("release", "--dry-run", "--version", finalVersion);
        await scenario.ShouldPassAndChangeNothingAsync("release", "--dry-run", "--version", "2.0.0-beta.2");
    }

    [Theory]
    [InlineData]
    [InlineData("docs: a")]
    public async Task NothingImportantAfterAPrerelease_IsNothingToDo(params string[] changes)
    {
        using var scenario = ReleaseScenario.CreateReleasedAs("2.0.0-beta.1", changes);

        await scenario.ShouldStopAsync(ExitCodes.WARNING_NO_WORK_NEEDED, "Nothing to release", "release", "--yes");
    }

    /// <summary>
    /// As in a branch for an old version, when there is a newer one on another branch.
    /// </summary>
    [Fact]
    public async Task ALastReleaseOfAnotherBranch_NeedsAVersion()
    {
        using var scenario = ReleaseScenario.CreateReleased("fix: a");
        var repository = scenario.Git.Repository;
        GitCommands.Checkout(repository, repository.CreateBranch("next"));
        scenario.Git.Commit("feat!: b");
        repository.ApplyTag("Shop/v.2.0.0");
        GitCommands.Checkout(repository, repository.Branches["main"]);
        scenario.Git.Push();

        await scenario.ShouldStopAsync(ExitCodes.ERROR_WRONG_INPUT, "The last release 2.0.0 is not in the history of this branch", "release", "--yes");
        await scenario.ShouldPassAndChangeNothingAsync("release", "--dry-run", "--version", "1.0.1");
    }

    /// <summary>
    /// A merged pull request of a release, before its tag.
    /// </summary>
    [Theory]
    [InlineData("release: release of Shop/v.1.0.1")]
    [InlineData("release: release of Shop/v.1.0.1 (#12)")]
    public async Task AReleaseWithoutATag_IsRefused(string message)
    {
        using var scenario = ReleaseScenario.CreateReleased("fix: a", message, "fix: b");
        const string expected = "Create the tag with 'mrepo release tag Shop/v.1.0.1 --yes', or say another version with --version.";

        await scenario.ShouldStopAsync(ExitCodes.ERROR_WRONG_INPUT, expected, "release", "--yes");
        await scenario.ShouldStopAsync(ExitCodes.ERROR_WRONG_INPUT, "only its tag is missing", "release", "--yes", "--version", "1.0.1");
        scenario.Errors.ShouldNotContain("Warning");
    }

    /// <summary>
    /// The person has decided, but may not know about the missing tag.
    /// </summary>
    [Fact]
    public async Task AReleaseWithoutATag_IsNamedForAGivenVersion()
    {
        using var scenario = ReleaseScenario.CreateReleased("fix: a", "release: release of Shop/v.1.0.1", "fix: b");
        var id = scenario.Git.Repository.Lookup<Commit>("HEAD~1").Sha[..7];

        (await scenario.RunAsync("release", "--dry-run", "--version", "1.0.2")).ShouldBe(ExitCodes.SUCCESS);

        scenario.Errors.ShouldBe($"Warning: The release Shop/v.1.0.1 has no tag yet (commit {id}), so its changes can be in this release again. Create the tag with 'mrepo release tag Shop/v.1.0.1 --yes' first, when they should not be.\n");
    }

    /// <summary>
    /// In a branch for an old version, the higher release of another branch does not hide the missing tag.
    /// </summary>
    [Fact]
    public async Task AReleaseWithoutATag_IsNamedAlsoNextToAHigherRelease()
    {
        using var scenario = ReleaseScenario.CreateReleased();
        var repository = scenario.Git.Repository;
        GitCommands.Checkout(repository, repository.CreateBranch("next"));
        scenario.Git.Commit("feat!: a");
        repository.ApplyTag("Shop/v.2.0.0");
        GitCommands.Checkout(repository, repository.Branches["main"]);
        scenario.Git.Commit("fix: b");
        scenario.Git.Commit("release: release of Shop/v.1.0.1");
        scenario.Git.Commit("fix: c");
        scenario.Git.Push();

        await scenario.ShouldStopAsync(ExitCodes.ERROR_WRONG_INPUT, "The release Shop/v.1.0.1 has no tag yet", "release", "--yes");
    }

    /// <summary>
    /// A prerelease counts only in the branches that have it. Here the same commit came to this branch as another one.
    /// </summary>
    [Fact]
    public async Task APrereleaseThatWasRebased_NeedsAVersion()
    {
        using var scenario = ReleaseScenario.CreateReleased("fix: a");
        var repository = scenario.Git.Repository;
        GitCommands.Checkout(repository, repository.CreateBranch("next"));
        scenario.Git.Commit("release: release of Shop/v.2.0.0-beta.1");
        var release = repository.Head.Tip;
        repository.ApplyTag("Shop/v.2.0.0-beta.1");
        GitCommands.Checkout(repository, repository.Branches["main"]);
        scenario.Git.Commit("release: release of Shop/v.2.0.0-beta.1");
        scenario.Git.Commit("fix: b");
        scenario.Git.Push();

        await scenario.ShouldStopAsync(ExitCodes.ERROR_WRONG_INPUT, $"but its tag is at commit {release.Sha[..7]} of another one.", "release", "--yes");

        scenario.Errors.ShouldNotContain("release tag");
        await scenario.ShouldPassAndChangeNothingAsync("release", "--dry-run", "--version", "2.0.0-beta.2");
    }

    [Theory]
    [InlineData("release: release of Shop/Api/v.9.0.0")]
    [InlineData("release: release of v.9.0.0")]
    [InlineData("release: release of Shop/v.0.9.0")]
    public async Task AReleaseOfSomethingElseWithoutATag_DoesNotMatter(string message)
    {
        using var scenario = ReleaseScenario.CreateReleased(message, "fix: a");

        await scenario.ShouldPassAndChangeNothingAsync("release", "--dry-run");

        scenario.Output.ShouldContain("Version:       1.0.1\n");
    }

    [Theory]
    [InlineData("1.0.0")]
    [InlineData("0.9")]
    [InlineData("1.0.0-beta.9")]
    public async Task AVersionThatIsNotHigher_IsRefused(string version)
    {
        using var scenario = ReleaseScenario.CreateReleased("fix: a");

        await scenario.ShouldStopAsync(ExitCodes.ERROR_WRONG_INPUT, "is not higher than the last release 1.0.0.", "release", "--yes", "--version", version);
    }

    /// <summary>
    /// The person has decided, so the command does not look for a reason.
    /// </summary>
    [Fact]
    public async Task AVersion_IsReleasedWithoutAnyChange()
    {
        using var scenario = ReleaseScenario.CreateReleased();
        var parent = scenario.Git.Repository.Head.Tip;

        (await scenario.RunAsync("release", "--yes", "--version", "1.2.0")).ShouldBe(ExitCodes.SUCCESS);

        scenario.ShouldBeReleaseCommit(scenario.Git.Remote.Branches["main"].Tip, parent, "1.2.0");
        scenario.Git.Read(ReleaseScenario.GetNotesPath("1.2.0")).ShouldNotContain("##");
    }
}
