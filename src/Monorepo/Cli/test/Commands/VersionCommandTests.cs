using System.Text.Json;
using System.Text.RegularExpressions;
using _42.Monorepo.Cli.UnitTests.Testing;
using LibGit2Sharp;
using Shouldly;
using Xunit;
using static _42.Monorepo.Cli.UnitTests.Testing.ScriptedConsole;

namespace _42.Monorepo.Cli.UnitTests.Commands;

/// <summary>
/// The commands that read, write or calculate a version, on a real git repository.
/// </summary>
[Collection(nameof(MrepoToolCollection))]
public class VersionCommandTests
{
    private const string ROOT = ".";
    private const string SHOP = "src/Shop";
    private const string SHOP_VERSION_FILE = "src/Shop/version.json";
    private const string PICK_ANOTHER_PRERELEASE = "Pick 'change version' to release another prerelease.\n";
    private const string BETA_DOES_NOT_COUNT = "The prerelease 2.0.0-beta.1 is not in the history of this branch, so it does not count.\n";
    private const string DOES_NOT_COUNT = "so it does not count";
    private const string NO_CHANGES_SINCE = "There are no changes since";

    private static readonly (string Question, string Answer)[] _releaseIt =
    [
        ("Please pick what to do next", "release it!"),
        ("Should I automatically prepare a commit", ENTER),
    ];

    [Theory]
    [InlineData("1.0", ENTER, "0.1-alpha", "v.0.1.0-alpha")]
    [InlineData("1.0", "1.0.0", "1.0.0", "v.1.0.0")]
    [InlineData("1.0.0", "2.1", "2.1", "v.2.1.0")]
    public async Task Release_TheFirstOne(string versionFile, string answer, string expectedVersion, string expectedTag)
    {
        using var git = new GitSandbox(versionFile);
        var console = new ScriptedConsole([("What should be the first version", answer), .. _releaseIt]);

        (await MrepoTool.RunAsync(git, ROOT, console, "release")).ShouldBe(ExitCodes.SUCCESS);

        ShouldBeReleased(git, expectedVersion, expectedTag);
    }

    [Theory]
    [InlineData("1.0", "v.1.0.0", "fix: a", "1.0", "v.1.0.1")]
    [InlineData("1.0", "v.1.0", "fix: a", "1.0", "v.1.0.1")]
    [InlineData("1.0", "v.1.0.3", "feat: a", "1.1", "v.1.1.0")]
    [InlineData("1.0", "v.1.0.3", "feat!: a", "2.0", "v.2.0.0")]
    [InlineData("1.0-beta.1", "v.1.0.0-beta.1", "fix: a", "1.0", "v.1.0.0")]
    [InlineData("1.0.0", "v.1.0.0", "fix: a", "1.0.1", "v.1.0.1")]
    [InlineData("1.0.3", "v.1.0.3", "fix: a", "1.0.4", "v.1.0.4")]
    [InlineData("1.0.3", "v.1.0.3", "feat: a", "1.1.0", "v.1.1.0")]
    [InlineData("1.0.3", "v.1.0.3", "feat!: a", "2.0.0", "v.2.0.0")]
    [InlineData("0.1.0-alpha", "v.0.1.0-alpha", "fix: a", "0.1.0", "v.0.1.0")]
    [InlineData("1.0.0-beta.1", "v.1.0.0-beta.1", "fix: a", "1.0.0", "v.1.0.0")]
    [InlineData("1.0.0-beta.1", "v.1.0.0-beta.1", "feat!: a", "1.0.0", "v.1.0.0")]
    public async Task Release_TheNextOne(string versionFile, string tag, string change, string expectedVersion, string expectedTag)
    {
        using var git = CreateReleased(versionFile, tag, change);

        (await MrepoTool.RunAsync(git, ROOT, new ScriptedConsole(_releaseIt), "release")).ShouldBe(ExitCodes.SUCCESS);

        ShouldBeReleased(git, expectedVersion, expectedTag);
    }

    [Theory]
    [InlineData("v.2.0.0-beta.1", "fix: a", "2.0.0")]
    [InlineData("v.2.0.0-beta.1", "feat!: a", "2.0.0")]
    [InlineData("v.1.1.0-beta.1", "fix: a", "1.1.0")]
    [InlineData("v.1.1.0-beta.1", "feat: a", "1.1.0")]
    [InlineData("v.1.0.4-beta.1", "docs: a", "1.0.4")]
    [InlineData("v.1.0.4-beta.1", "an unknown change", "1.0.4")]
    public async Task Release_AfterAPrerelease_OffersItsFinalVersion(string prereleaseTag, string change, string expectedVersion)
    {
        using var git = CreateReleased("1.0.3", "v.1.0.3", "fix: in the beta");
        git.Repository.ApplyTag(prereleaseTag);
        git.Commit(change);
        var console = new ScriptedConsole(_releaseIt);

        (await MrepoTool.RunAsync(git, ROOT, console, "release")).ShouldBe(ExitCodes.SUCCESS);

        console.Output.ShouldContain(
            $"The last release {prereleaseTag[2..]} is a prerelease, so its final version {expectedVersion} is offered. It has all changes since 1.0.3.\n{PICK_ANOTHER_PRERELEASE}");
        ShouldBeReleased(git, expectedVersion, $"v.{expectedVersion}");
    }

    [Theory]
    [InlineData("v.1.1.0-beta.1", "feat!: in the beta", "fix: a", "2.0.0")]
    [InlineData("v.1.1.0-beta.1", "fix: in the beta", "feat!: a", "2.0.0")]
    [InlineData("v.1.0.4-beta.1", "feat: in the beta", "fix: a", "1.1.0")]
    public async Task Release_AfterAPrereleaseThatIsTooLow_OffersAHigherVersion(string prereleaseTag, string betaChange, string change, string expectedVersion)
    {
        using var git = CreateReleased("1.0.3", "v.1.0.3", betaChange);
        git.Repository.ApplyTag(prereleaseTag);
        git.Commit(change);
        var console = new ScriptedConsole(_releaseIt);

        (await MrepoTool.RunAsync(git, ROOT, console, "release")).ShouldBe(ExitCodes.SUCCESS);

        var finalVersion = prereleaseTag[2..].Split('-')[0];
        console.Output.ShouldContain(
            $"The last release {prereleaseTag[2..]} is a prerelease, but the changes since 1.0.3 need a higher version than {finalVersion}.\n{PICK_ANOTHER_PRERELEASE}");
        ShouldBeReleased(git, expectedVersion, $"v.{expectedVersion}");
    }

    [Fact]
    public async Task Release_AfterAPrerelease_CountsFromTheNewestStableRelease()
    {
        using var git = CreateReleased("2.1.0-beta.1", "v.1.0.3", "feat!: b");
        git.Repository.ApplyTag("v.2.0.0");
        git.Commit("feat!: in the beta");
        git.Repository.ApplyTag("v.2.1.0-beta.1");

        (await MrepoTool.RunAsync(git, ROOT, new ScriptedConsole(_releaseIt), "release")).ShouldBe(ExitCodes.SUCCESS);

        ShouldBeReleased(git, "3.0.0", "v.3.0.0");
    }

    [Theory]
    [InlineData("docs: a")]
    [InlineData("an unknown change")]
    public async Task Release_AfterAPrereleaseWithoutAnImportantChange_DoesNotAsk(string change)
    {
        using var git = CreateReleased("1.0.4-beta.1", "v.1.0.3", change);
        git.Repository.ApplyTag("v.1.0.4-beta.1");

        (await MrepoTool.RunAsync(git, ROOT, new ScriptedConsole(_releaseIt), "release")).ShouldBe(ExitCodes.SUCCESS);

        ShouldBeReleased(git, "1.0.4", "v.1.0.4");
    }

    [Fact]
    public async Task Release_AfterAPrereleaseWithoutANewChange_OffersItsFinalVersion()
    {
        using var git = new GitSandbox("2.0.0-beta.1");
        git.Repository.ApplyTag("v.2.0.0-beta.1");
        var console = new ScriptedConsole(_releaseIt);

        (await MrepoTool.RunAsync(git, ROOT, console, "release")).ShouldBe(ExitCodes.SUCCESS);

        console.Output.ShouldContain("It has all changes since the beginning.");
        ShouldBeReleased(git, "2.0.0", "v.2.0.0");
        git.Read("docs/release-notes/2.0.0.md").ShouldContain("- add the shop");
    }

    [Fact]
    public async Task Release_AfterAStableReleaseWithoutANewChange_IsAborted()
    {
        using var git = new GitSandbox("1.0.0");
        git.Repository.ApplyTag("v.1.0.0-beta.1");
        git.Repository.ApplyTag("v.1.0.0");
        var console = new ScriptedConsole();

        (await MrepoTool.RunAsync(git, ROOT, console, "release")).ShouldBe(ExitCodes.WARNING_ABORTED);

        console.Output.ShouldContain("No changes have been detected, the release is aborted.");
    }

    [Fact]
    public async Task Release_AfterAPrereleaseOfAnotherBranch_WithoutAChangeInThisOne_IsAborted()
    {
        using var git = new GitSandbox("1.0.3");
        git.Repository.ApplyTag("v.1.0.3");
        TagInAnotherBranch(git, "v.2.0.0-beta.1");
        var console = new ScriptedConsole();

        (await MrepoTool.RunAsync(git, ROOT, console, "release")).ShouldBe(ExitCodes.WARNING_ABORTED);

        console.Output.ShouldContain(BETA_DOES_NOT_COUNT);
        console.Output.ShouldContain("No changes have been detected, the release is aborted.");
    }

    /// <summary>
    /// A beta of the branch 'next' says nothing about the version of 'main', which does not have its changes.
    /// </summary>
    [Theory]
    [InlineData("fix: a", "1.0.4")]
    [InlineData("feat: a", "1.1.0")]
    [InlineData("feat!: a", "2.0.0")]
    public async Task Release_AfterAPrereleaseOfAnotherBranch_CountsFromTheReleaseOfThisOne(string change, string expectedVersion)
    {
        using var git = CreateReleased("1.0.3", "v.1.0.3", "fix: in both branches");
        TagInAnotherBranch(git, "v.2.0.0-beta.1");
        git.Commit(change);
        var console = new ScriptedConsole(_releaseIt);

        (await MrepoTool.RunAsync(git, ROOT, console, "release")).ShouldBe(ExitCodes.SUCCESS);

        console.Output.ShouldContain("There is already 2 releases and the latest is 2.0.0-beta.1\n");
        console.Output.ShouldContain(BETA_DOES_NOT_COUNT);
        console.Output.ShouldNotContain("is a prerelease");
        console.Output.ShouldNotContain(PICK_ANOTHER_PRERELEASE);
        ShouldBeReleased(git, expectedVersion, $"v.{expectedVersion}");
        git.Read($"docs/release-notes/{expectedVersion}.md").ShouldContain("in both branches");
    }

    [Fact]
    public async Task Release_OfAHarmlessChange_AfterAPrereleaseOfAnotherBranch_Asks()
    {
        using var git = CreateReleased("1.0.3", "v.1.0.3", "docs: a");
        TagInAnotherBranch(git, "v.2.0.0-beta.1");
        var console = new ScriptedConsole(
            [("Do you want to proceed with the release", "y"), ("Please provide the version", ENTER), .. _releaseIt]);

        (await MrepoTool.RunAsync(git, ROOT, console, "release")).ShouldBe(ExitCodes.SUCCESS);

        ShouldBeReleased(git, "1.0.4", "v.1.0.4");
    }

    [Fact]
    public async Task Release_AfterTwoPrereleasesOfAnotherBranch_CountsNoneOfThem()
    {
        using var git = CreateReleased("1.0.3", "v.1.0.3", "fix: a");
        TagInAnotherBranch(git, "v.2.0.0-beta.1", "v.2.0.0-beta.2");

        (await MrepoTool.RunAsync(git, ROOT, new ScriptedConsole(_releaseIt), "release")).ShouldBe(ExitCodes.SUCCESS);

        ShouldBeReleased(git, "1.0.4", "v.1.0.4");
    }

    [Fact]
    public async Task Release_InASupportBranch_DoesNotCountAPrereleaseOfMain()
    {
        using var git = CreateReleased("1.0.3", "v.1.0.3", "feat!: in the beta");
        git.Repository.ApplyTag("v.2.0.0-beta.1");
        LibGit2Sharp.Commands.Checkout(git.Repository, git.Repository.CreateBranch("support/1.x", "v.1.0.3"));
        git.Commit("fix: a");
        var console = new ScriptedConsole([("Do you want to proceed anyway", "y"), .. _releaseIt]);

        (await MrepoTool.RunAsync(git, ROOT, console, "release")).ShouldBe(ExitCodes.SUCCESS);

        ShouldBeReleased(git, "1.0.4", "v.1.0.4");
    }

    /// <summary>
    /// Issue 424-580 is about the stable release of another branch, and will change the expected version.
    /// </summary>
    [Fact]
    public async Task Release_AfterAStableReleaseOfAnotherBranch_CountsIt()
    {
        using var git = CreateReleased("1.0.3", "v.1.0.3", "fix: a");
        TagInAnotherBranch(git, "v.2.0.0", "v.2.1.0-beta.1");
        git.Commit("fix: b");
        var console = new ScriptedConsole(_releaseIt);

        (await MrepoTool.RunAsync(git, ROOT, console, "release")).ShouldBe(ExitCodes.SUCCESS);

        console.Output.ShouldContain("The prerelease 2.1.0-beta.1 is not in the history of this branch");
        ShouldBeReleased(git, "2.0.1", "v.2.0.1");
    }

    /// <summary>
    /// The changes from before the start of the other branch belong to the next beta of this one.
    /// </summary>
    [Fact]
    public async Task Release_OfAnotherPrerelease_DoesNotStopAtALowerPrereleaseOfAnotherBranch()
    {
        using var git = CreateReleased("2.0.0-beta.1", "v.1.0.3", "feat!: in the first beta");
        git.Repository.ApplyTag("v.2.0.0-beta.1");
        git.Commit("fix: in both branches");
        TagInAnotherBranch(git, "v.1.1.0-beta.1");
        var console = new ScriptedConsole([.. ChangeVersionTo("2.0.0-beta.2"), .. _releaseIt]);

        (await MrepoTool.RunAsync(git, ROOT, console, "release")).ShouldBe(ExitCodes.SUCCESS);

        console.Output.ShouldNotContain(DOES_NOT_COUNT);
        console.Output.ShouldNotContain(NO_CHANGES_SINCE);
        ShouldBeReleased(git, "2.0.0-beta.2", "v.2.0.0-beta.2");
        git.Read("docs/release-notes/2.0.0-beta.2.md").ShouldContain("in both branches");
    }

    /// <summary>
    /// The changes of the beta are not in 2.0.0, so they belong to the next stable release.
    /// </summary>
    [Fact]
    public async Task Release_AfterAPrereleaseThatWasMergedAfterItsStableVersion_HasItsChanges()
    {
        using var git = CreateReleased("2.0.0", "v.1.0.3", "feat!: in this branch");
        TagInAnotherBranch(git, "v.2.0.0-beta.1");
        git.Repository.ApplyTag("v.2.0.0");
        MergeTheOtherBranch(git);

        (await MrepoTool.RunAsync(git, ROOT, new ScriptedConsole(_releaseIt), "release")).ShouldBe(ExitCodes.SUCCESS);

        ShouldBeReleased(git, "3.0.0", "v.3.0.0");
        var notes = git.Read("docs/release-notes/3.0.0.md");
        notes.ShouldContain("in the beta");
        notes.ShouldNotContain("in this branch");
    }

    [Fact]
    public async Task Release_AfterPrereleasesOfTwoBranches_OffersTheFinalVersionOfThisOne()
    {
        using var git = CreateReleased("1.0.3", "v.1.0.3", "feat: in the beta of this branch");
        git.Repository.ApplyTag("v.1.1.0-beta.1");
        TagInAnotherBranch(git, "v.2.0.0-beta.1");
        var console = new ScriptedConsole([.. ChangeVersionTo("1.1.0-beta.2"), .. ChangeVersionTo("1.1.0"), .. _releaseIt]);

        (await MrepoTool.RunAsync(git, ROOT, console, "release")).ShouldBe(ExitCodes.SUCCESS);

        console.Output.ShouldContain("The last release 1.1.0-beta.1 is a prerelease, so its final version 1.1.0 is offered.");
        console.Output.ShouldContain($"{NO_CHANGES_SINCE} 1.1.0-beta.1.\n");
        ShouldBeReleased(git, "1.1.0", "v.1.1.0");
    }

    [Fact]
    public async Task Release_AfterAPrereleaseOfAMergedBranch_OffersItsFinalVersion()
    {
        using var git = CreateReleased("1.0.3", "v.1.0.3", "fix: a");
        TagInAnotherBranch(git, "v.2.0.0-beta.1");
        git.Commit("fix: b");
        MergeTheOtherBranch(git);
        var console = new ScriptedConsole(_releaseIt);

        (await MrepoTool.RunAsync(git, ROOT, console, "release")).ShouldBe(ExitCodes.SUCCESS);

        console.Output.ShouldContain("The last release 2.0.0-beta.1 is a prerelease, so its final version 2.0.0 is offered.");
        console.Output.ShouldNotContain(DOES_NOT_COUNT);
        ShouldBeReleased(git, "2.0.0", "v.2.0.0");
        git.Read("docs/release-notes/2.0.0.md").ShouldContain("in the beta");
    }

    /// <summary>
    /// The walk of git goes by the dates of the commits, so a computer with a wrong clock can mislead it.
    /// </summary>
    [Fact]
    public async Task Release_AfterAPrerelease_OffersItsFinalVersion_WhenACommitHasAWrongDate()
    {
        static DateTimeOffset Day(int day) => new(2026, 2, day, 12, 0, 0, TimeSpan.Zero);

        using var git = new GitSandbox("1.0.3");

        for (var day = 1; day <= 10; day++)
        {
            git.Commit("docs: a", Day(day));
        }

        git.Commit("fix: a", Day(11));
        git.Repository.ApplyTag("v.1.0.3");
        git.Repository.CreateBranch("next");
        git.Commit("feat: in the beta", Day(12));
        git.Repository.ApplyTag("v.2.0.0-beta.1");
        git.Commit("fix: b", Day(12));
        git.Commit("fix: with a wrong date", Day(5));
        LibGit2Sharp.Commands.Checkout(git.Repository, "next");
        git.Commit("fix: c", Day(13));
        LibGit2Sharp.Commands.Checkout(git.Repository, "main");
        MergeTheOtherBranch(git, Day(14));

        (await MrepoTool.RunAsync(git, ROOT, new ScriptedConsole(_releaseIt), "release")).ShouldBe(ExitCodes.SUCCESS);

        ShouldBeReleased(git, "2.0.0", "v.2.0.0");
    }

    /// <summary>
    /// The merged branch starts far behind the stable release, and leads to a breaking change that is already in it.
    /// </summary>
    [Theory]
    [InlineData("v.1.1.0-beta.1", "1.1.0")]
    [InlineData(null, "1.0.1")]
    public async Task Release_AfterAMergeOfAnOldBranch_DoesNotListReleasedChanges(string? prereleaseTag, string expectedVersion)
    {
        using var git = new GitSandbox("1.0.0");
        git.Commit("feat!: already released");
        git.Repository.CreateBranch("next");
        git.CommitMany("docs: a", 150);
        git.Repository.ApplyTag("v.1.0.0");
        LibGit2Sharp.Commands.Checkout(git.Repository, "next");
        git.Commit("fix: in the old branch");

        if (prereleaseTag is not null)
        {
            git.Repository.ApplyTag(prereleaseTag);
        }

        LibGit2Sharp.Commands.Checkout(git.Repository, "main");
        MergeTheOtherBranch(git);

        (await MrepoTool.RunAsync(git, ROOT, new ScriptedConsole(_releaseIt), "release")).ShouldBe(ExitCodes.SUCCESS);

        ShouldBeReleased(git, expectedVersion, $"v.{expectedVersion}");
        var notes = git.Read($"docs/release-notes/{expectedVersion}.md");
        notes.ShouldContain("in the old branch");
        notes.ShouldNotContain("already released");
    }

    [Fact]
    public async Task Release_AfterManyUnknownChanges_FindsTheBreakingChangeBehindThem()
    {
        using var git = CreateReleased("1.0.0", "v.1.0.0", "feat!: in the first beta");
        git.Repository.ApplyTag("v.1.1.0-beta.1");
        git.CommitMany("an unknown change", 1100);
        git.Repository.ApplyTag("v.1.1.0-beta.2");
        git.Commit("fix: a");
        var console = new ScriptedConsole(_releaseIt);

        (await MrepoTool.RunAsync(git, ROOT, console, "release")).ShouldBe(ExitCodes.SUCCESS);

        console.Output.ShouldContain("unknown (danger changes) [200]");
        ShouldBeReleased(git, "2.0.0", "v.2.0.0");
        git.Read("docs/release-notes/2.0.0.md").ShouldContain("in the first beta");
    }

    [Fact]
    public async Task Release_AfterAChangeOutsideOfTheFolder_LeavesItOut()
    {
        using var git = CreateReleased("1.0.0", "v.1.0.0", "fix: in the folder");
        git.Write("docs/readme.md", "outside of src");
        LibGit2Sharp.Commands.Stage(git.Repository, "*");
        var signature = git.Repository.Head.Tip.Author;
        git.Repository.Commit("feat!: only in the docs", signature, signature);

        (await MrepoTool.RunAsync(git, ROOT, new ScriptedConsole(_releaseIt), "release")).ShouldBe(ExitCodes.SUCCESS);

        ShouldBeReleased(git, "1.0.1", "v.1.0.1");
        git.Read("docs/release-notes/1.0.1.md").ShouldNotContain("only in the docs");
    }

    [Fact]
    public async Task Release_WithOnlyAPrereleaseOfAnotherBranch_AsksForTheFirstVersion()
    {
        using var git = new GitSandbox("1.0.0");
        TagInAnotherBranch(git, "v.2.0.0-beta.1");
        var console = new ScriptedConsole([("What should be the first version", "1.0.0"), .. _releaseIt]);

        (await MrepoTool.RunAsync(git, ROOT, console, "release")).ShouldBe(ExitCodes.SUCCESS);

        ShouldBeReleased(git, "1.0.0", "v.1.0.0");
        git.Read("docs/release-notes/1.0.0.md").ShouldContain("add the shop");
    }

    [Fact]
    public async Task Release_AfterAStableReleaseThatFollowsAPrerelease_WithoutANewChange_IsAborted()
    {
        using var git = CreateReleased("1.1.0", "v.2.0.0-beta.1", "feat: a");
        git.Repository.ApplyTag("v.1.1.0");
        var console = new ScriptedConsole();

        (await MrepoTool.RunAsync(git, ROOT, console, "release")).ShouldBe(ExitCodes.WARNING_ABORTED);

        console.Output.ShouldContain("No changes have been detected, the release is aborted.");
    }

    [Fact]
    public async Task Release_WithOnlyUnknownChanges_OffersTheNextPatch()
    {
        using var git = CreateReleased("1.0.3", "v.1.0.3", "an unknown change");
        var console = new ScriptedConsole(
            [("Do you want to proceed with the release", "y"), ("Please provide the version", ENTER), .. _releaseIt]);

        (await MrepoTool.RunAsync(git, ROOT, console, "release")).ShouldBe(ExitCodes.SUCCESS);

        console.Output.ShouldContain("There are only unknown changes [1]");
        ShouldBeReleased(git, "1.0.4", "v.1.0.4");
    }

    [Fact]
    public async Task Release_AfterAPrerelease_ShowsTheChangesOfThePickedVersion()
    {
        using var git = CreateReleasedTwoBetas();
        var console = new ScriptedConsole([.. ChangeVersionTo("2.0.0-beta.3"), .. ChangeVersionTo("2.0.0"), .. _releaseIt]);

        (await MrepoTool.RunAsync(git, ROOT, console, "release")).ShouldBe(ExitCodes.SUCCESS);

        Regex.Matches(console.Output, @"patch \(code changes\) \[(\d)\]")
            .Select(match => match.Groups[1].Value)
            .ShouldBe(["2", "1", "2"]);
    }

    [Fact]
    public async Task Release_OfAFinalVersion_HasTheChangesOfAllItsPrereleases()
    {
        using var git = CreateReleasedTwoBetas();

        (await MrepoTool.RunAsync(git, ROOT, new ScriptedConsole(_releaseIt), "release")).ShouldBe(ExitCodes.SUCCESS);

        ShouldBeReleased(git, "2.0.0", "v.2.0.0");
        var notes = git.Read("docs/release-notes/2.0.0.md");
        notes.ShouldContain("in the first beta");
        notes.ShouldContain("in the second beta");
        notes.ShouldContain("after the betas");
        notes.ShouldNotContain("add the shop");
    }

    [Fact]
    public async Task Release_OfAnotherPrerelease_HasOnlyItsOwnChanges()
    {
        using var git = CreateReleasedTwoBetas();
        var console = new ScriptedConsole([.. ChangeVersionTo("2.0.0-beta.3"), .. _releaseIt]);

        (await MrepoTool.RunAsync(git, ROOT, console, "release")).ShouldBe(ExitCodes.SUCCESS);

        ShouldBeReleased(git, "2.0.0-beta.3", "v.2.0.0-beta.3");
        var notes = git.Read("docs/release-notes/2.0.0-beta.3.md");
        notes.ShouldContain("after the betas");
        notes.ShouldNotContain("in the first beta");
        notes.ShouldNotContain("in the second beta");
    }

    /// <summary>
    /// The final version can be released without a new change. Another beta would be empty, so the tool says it.
    /// </summary>
    [Fact]
    public async Task Release_OfAnotherPrereleaseWithoutANewChange_SaysThatItIsEmpty()
    {
        using var git = CreateReleased("2.0.0-beta.1", "v.1.0.3", "feat!: in the beta");
        git.Repository.ApplyTag("v.2.0.0-beta.1");

        var final = new ScriptedConsole(("Please pick what to do next", "abort"));
        (await MrepoTool.RunAsync(git, ROOT, final, "release")).ShouldBe(ExitCodes.WARNING_ABORTED);
        final.Output.ShouldNotContain(NO_CHANGES_SINCE);

        var prerelease = new ScriptedConsole([.. ChangeVersionTo("2.0.0-beta.2"), .. _releaseIt]);
        (await MrepoTool.RunAsync(git, ROOT, prerelease, "release")).ShouldBe(ExitCodes.SUCCESS);
        prerelease.Output.ShouldContain($"{NO_CHANGES_SINCE} 2.0.0-beta.1.\n");
        ShouldBeReleased(git, "2.0.0-beta.2", "v.2.0.0-beta.2");
    }

    [Theory]
    [InlineData("fix: a")]
    [InlineData("docs: a")]
    [InlineData("an unknown change")]
    public async Task Release_OfAnotherPrereleaseWithANewChange_DoesNotSayThatItIsEmpty(string change)
    {
        using var git = CreateReleased("2.0.0-beta.1", "v.1.0.3", "feat!: in the beta");
        git.Repository.ApplyTag("v.2.0.0-beta.1");
        git.Commit(change);
        var console = new ScriptedConsole([.. ChangeVersionTo("2.0.0-beta.2"), .. _releaseIt]);

        (await MrepoTool.RunAsync(git, ROOT, console, "release")).ShouldBe(ExitCodes.SUCCESS);

        console.Output.ShouldNotContain(NO_CHANGES_SINCE);
    }

    [Fact]
    public async Task Release_OfAFeatureWithAnEmojiCode_ListsItOnce()
    {
        using var git = new GitSandbox("1.0.3");
        git.Write("mrepo.json", git.Read("mrepo.json").Replace("\"feat\"", "\"feat\", \":sparkles:\", \":lipstick:\""));
        git.Commit("docs: a");
        git.Repository.ApplyTag("v.1.0.3");
        git.Commit(":sparkles:(api): add a search");
        git.Commit(":lipstick:(api): change the colors");

        (await MrepoTool.RunAsync(git, ROOT, new ScriptedConsole(_releaseIt), "release")).ShouldBe(ExitCodes.SUCCESS);

        var sections = git.Read("docs/release-notes/1.1.0.md").Split("## Minor changes");
        sections.Length.ShouldBe(2);
        sections[0].ShouldContain("add a search");
        sections[1].ShouldNotContain("add a search");
        sections[1].ShouldContain("change the colors");
    }

    /// <summary>
    /// The unknown changes are the ones of the version in the preview, so the option comes and goes with it.
    /// </summary>
    [Fact]
    public async Task Release_AfterAPrerelease_ShowsTheUnknownChangesOfThePickedVersion()
    {
        using var git = CreateReleased("1.0.3", "v.1.0.3", "unknown in the beta");
        git.Repository.ApplyTag("v.2.0.0-beta.1");
        git.Commit("fix: a");
        (string Question, string Answer) showUnknown = ("Please pick what to do next", "show unknown changes");

        var final = new ScriptedConsole(showUnknown, ("Please pick what to do next", "abort"));
        (await MrepoTool.RunAsync(git, ROOT, final, "release")).ShouldBe(ExitCodes.WARNING_ABORTED);
        final.Output.ShouldContain("unknown in the beta\n");

        var prerelease = new ScriptedConsole([.. ChangeVersionTo("2.0.0-beta.2"), showUnknown]);
        (await Should.ThrowAsync<InvalidOperationException>(() => MrepoTool.RunAsync(git, ROOT, prerelease, "release")))
            .Message.ShouldBe("Sequence contains no matching element");
    }

    [Fact]
    public async Task Release_OfAWorksteadAfterAPrerelease_OffersItsFinalVersion()
    {
        using var git = new GitSandbox("1.1");
        git.Write(SHOP_VERSION_FILE, """{ "version": "2.0.0-beta.1", "inherit": true, "pathFilters": [ "." ] }""");
        git.Commit("feat!: a");
        git.Repository.ApplyTag("Shop/v.2.0.0-beta.1");

        (await MrepoTool.RunAsync(git, SHOP, new ScriptedConsole(_releaseIt), "release")).ShouldBe(ExitCodes.SUCCESS);

        ReadReleasedVersion(git, SHOP_VERSION_FILE).ShouldBe("2.0.0");
        git.Repository.Head.FriendlyName.ShouldBe("release/Shop/v.2.0.0");
        git.Read("docs/Shop/release-notes/2.0.0.md").ShouldContain("Breaking changes");
    }

    [Theory]
    [InlineData("1.0", "1.0")]
    [InlineData("1.0.3", "1.0.4")]
    public async Task Release_OfAHarmlessChange_OffersTheNextPatch(string versionFile, string expectedVersion)
    {
        using var git = CreateReleased(versionFile, "v.1.0.3", "docs: a");
        var console = new ScriptedConsole(
            [("Do you want to proceed with the release", "y"), ("Please provide the version", ENTER), .. _releaseIt]);

        (await MrepoTool.RunAsync(git, ROOT, console, "release")).ShouldBe(ExitCodes.SUCCESS);

        console.Output.ShouldContain("There are no changes which should affect the version.");
        ShouldBeReleased(git, expectedVersion, "v.1.0.4");
    }

    [Theory]
    [InlineData(ENTER, "1.0", "v.1.0.4")]
    [InlineData("1.0.0", "1.0.0", "v.1.0.0")]
    [InlineData("1.5-rc.1", "1.5-rc.1", "v.1.5.0-rc.1")]
    public async Task Release_WithAChangedVersion_KeepsThePatchOfTheOfferedOne(string answer, string expectedVersion, string expectedTag)
    {
        using var git = CreateReleased("1.0", "v.1.0.3", "fix: a");
        var console = new ScriptedConsole(
            [("Please pick what to do next", "change version"), ("Please provide new version", answer), .. _releaseIt]);

        (await MrepoTool.RunAsync(git, ROOT, console, "release")).ShouldBe(ExitCodes.SUCCESS);

        ShouldBeReleased(git, expectedVersion, expectedTag);
    }

    [Fact]
    public async Task Release_WithTheOfferedVersionTypedAgain_KeepsItsPatch()
    {
        using var git = CreateReleased("1.0", "v.1.0.3", "fix: a");
        var console = new ScriptedConsole([.. ChangeVersionTo("2.0"), .. ChangeVersionTo("1.0"), .. _releaseIt]);

        (await MrepoTool.RunAsync(git, ROOT, console, "release")).ShouldBe(ExitCodes.SUCCESS);

        ShouldBeReleased(git, "1.0", "v.1.0.4");
    }

    [Fact]
    public async Task Release_OfAHarmlessChange_WithTheOfferedVersionTypedLater_KeepsItsPatch()
    {
        using var git = CreateReleased("1.0", "v.1.0.3", "docs: a");
        var console = new ScriptedConsole(
            [("Do you want to proceed with the release", "y"), ("Please provide the version", "2.0"), .. ChangeVersionTo("1.0"), .. _releaseIt]);

        (await MrepoTool.RunAsync(git, ROOT, console, "release")).ShouldBe(ExitCodes.SUCCESS);

        ShouldBeReleased(git, "1.0", "v.1.0.4");
    }

    [Fact]
    public async Task Release_WithAVersionFileThatIsNotCommitted_CommitsIt()
    {
        using var git = CreateReleased("1.0", "v.1.0.3", "feat: a");
        var console = new ScriptedConsole(("Do you want to update 'version.json'", "y"));
        (await MrepoTool.RunAsync(git, ROOT, console, "update", "version", "1.1")).ShouldBe(ExitCodes.SUCCESS);

        (await MrepoTool.RunAsync(git, ROOT, new ScriptedConsole(_releaseIt), "release")).ShouldBe(ExitCodes.SUCCESS);

        ShouldBeReleased(git, "1.1", "v.1.1.0");
    }

    [Theory]
    [InlineData("""{ "version": "1.0-beta.{height}", "inherit": true, "pathFilters": [ "." ] }""")]
    [InlineData("""{ "version": "1.0", "inherit": true, "pathFilters": [ "." ], }""")]
    public async Task Release_OfAWorksteadWithItsOwnVersion_WritesItsFile(string versionFile)
    {
        using var git = new GitSandbox("1.1");
        git.Write(SHOP_VERSION_FILE, versionFile);
        git.Commit("docs: a");
        git.Repository.ApplyTag("Shop/v.1.0.3");
        git.Commit("feat: a");

        (await MrepoTool.RunAsync(git, SHOP, new ScriptedConsole(_releaseIt), "release")).ShouldBe(ExitCodes.SUCCESS);

        ReadReleasedVersion(git, SHOP_VERSION_FILE).ShouldBe("1.1");
    }

    /// <summary>
    /// On a public branch the current version has no suffix of the commit, so it can be the same as the typed one.
    /// </summary>
    [Theory]
    [InlineData("1.0", "1.0.2", "1.0.2")]
    [InlineData("1.0.0", "1.0.0", "1.0")]
    public async Task Release_WithTheCurrentVersionTyped_WritesItAsTyped(string versionFile, string currentVersion, string answer)
    {
        using var git = new GitSandbox(null);
        git.Write("version.json", $$"""{ "version": "{{versionFile}}", "publicReleaseRefSpec": [ "^refs/heads/main$" ] }""");
        git.Commit("feat: a");
        git.Commit("feat: b");
        var console = new ScriptedConsole([("What should be the first version", answer), .. _releaseIt]);

        (await MrepoTool.RunAsync(git, ROOT, console, "release")).ShouldBe(ExitCodes.SUCCESS);

        console.Output.ShouldContain($"The current version is {currentVersion}\n");
        ShouldBeReleased(git, answer, $"v.{currentVersion}");
    }

    [Fact]
    public async Task Release_WithTheSameTextInTheVersionFile_LeavesTheFileAlone()
    {
        const string VERSION_FILE = """
            {
              // the main version
              "version": "1.0"
            }
            """;
        using var git = new GitSandbox(null);
        git.Write("version.json", VERSION_FILE);
        git.Commit("feat: a");
        git.Repository.ApplyTag("v.1.0.3");
        git.Commit("fix: a");
        var console = new ScriptedConsole(_releaseIt);

        (await MrepoTool.RunAsync(git, ROOT, console, "release")).ShouldBe(ExitCodes.SUCCESS);

        git.Read("version.json").ShouldBe(VERSION_FILE);
        git.Repository.Head.FriendlyName.ShouldBe("release/v.1.0.4");
        console.Output.ShouldNotContain("Version.json file needs to be updated");
    }

    [Fact]
    public async Task Release_OfAWorksteadThatInheritsItsVersion_TakesTheOneOfTheParent()
    {
        using var git = new GitSandbox("1.0.0");
        git.Write(SHOP_VERSION_FILE, """{ "inherit": true, "pathFilters": [ "." ] }""");
        git.Commit("docs: a");
        git.Repository.ApplyTag("Shop/v.1.0.0");
        git.Commit("fix: a");

        (await MrepoTool.RunAsync(git, SHOP, new ScriptedConsole(_releaseIt), "release")).ShouldBe(ExitCodes.SUCCESS);

        ReadReleasedVersion(git, SHOP_VERSION_FILE).ShouldBe("1.0.1");
        git.Repository.Head.FriendlyName.ShouldBe("release/Shop/v.1.0.1");
    }

    [Theory]
    [InlineData(ROOT, "release/v.1.0.1", "release/v.1.0.1", "already exists.", "Delete the branch release/v.1.0.1, or")]
    [InlineData(ROOT, "release/v.1.0.1", "release/v.1.0.1/fix", "cannot be created because of the existing branch release/v.1.0.1/fix.", "Delete the branch release/v.1.0.1/fix, or")]
    [InlineData(ROOT, "release/v.1.0.1", "release", "cannot be created because of the existing branch release.", "Rename or delete the branch release, another version does not help.")]
    [InlineData(SHOP, "release/Shop/v.1.0.1", "release/Shop/v.1.0.1", "already exists.", "Delete the branch release/Shop/v.1.0.1, or")]
    [InlineData(SHOP, "release/Shop/v.1.0.1", "release/Shop", "cannot be created because of the existing branch release/Shop.", "Rename or delete the branch release/Shop, another version does not help.")]
    public async Task Release_WithABranchInTheWay_ChangesNothing(string folder, string branch, string existingBranch, string reason, string advice)
    {
        using var git = CreateReleasedWithShop();
        var existingCommit = git.Repository.CreateBranch(existingBranch, "HEAD~1").Tip;
        var (commit, branches) = (git.Repository.Head.Tip, git.Repository.Branches.Select(b => b.FriendlyName).ToList());
        var console = new ScriptedConsole(_releaseIt);

        (await MrepoTool.RunAsync(git, folder, console, "release")).ShouldBe(ExitCodes.WARNING_ABORTED);

        console.Output.ShouldContain($"The branch {branch} {reason}\nNothing has been changed. {advice}");
        git.Repository.RetrieveStatus().ShouldBeEmpty();
        git.Repository.Head.FriendlyName.ShouldBe("main");
        git.Repository.Head.Tip.ShouldBe(commit);
        git.Repository.Branches.Select(b => b.FriendlyName).ShouldBe(branches);
        git.Repository.Branches[existingBranch].Tip.ShouldBe(existingCommit);
    }

    [Fact]
    public async Task Release_WithTwoBranchesInTheWay_NamesBoth()
    {
        using var git = CreateReleased("1.0.0", "v.1.0.0", "fix: a");
        git.Repository.CreateBranch("release/v.1.0.1/a");
        git.Repository.CreateBranch("release/v.1.0.1/b");
        var console = new ScriptedConsole(_releaseIt);

        (await MrepoTool.RunAsync(git, ROOT, console, "release")).ShouldBe(ExitCodes.WARNING_ABORTED);

        console.Output.ShouldContain("cannot be created because of the existing branches release/v.1.0.1/a, release/v.1.0.1/b.\n");
        console.Output.ShouldContain("Delete the branches release/v.1.0.1/a, release/v.1.0.1/b, or");
    }

    [Fact]
    public async Task Release_WithItsBranchInAnotherLetterCase_NamesTheExistingOne()
    {
        using var git = CreateReleased("1.0.0", "v.1.0.0", "fix: a");
        git.Repository.Config.Set("core.ignorecase", true);
        git.Repository.CreateBranch("Release/V.1.0.1");
        var console = new ScriptedConsole(_releaseIt);

        (await MrepoTool.RunAsync(git, ROOT, console, "release")).ShouldBe(ExitCodes.WARNING_ABORTED);

        console.Output.ShouldContain("The branch release/v.1.0.1 cannot be created because of the existing branch Release/V.1.0.1.\n");
        console.Output.ShouldContain("Delete the branch Release/V.1.0.1, or");
    }

    [Theory]
    [InlineData("release/v.1.0.1")]
    [InlineData("release")]
    public async Task Release_WithABranchInTheWay_ButWithoutTheCommit_WritesTheFiles(string existingBranch)
    {
        using var git = CreateReleased("1.0.0", "v.1.0.0", "fix: a");
        git.Repository.CreateBranch(existingBranch);
        var commit = git.Repository.Head.Tip;
        var console = new ScriptedConsole(
            ("Please pick what to do next", "release it!"),
            ("Should I automatically prepare a commit", "n"));

        (await MrepoTool.RunAsync(git, ROOT, console, "release")).ShouldBe(ExitCodes.SUCCESS);

        console.Output.ShouldContain("Don't forget to create the tag after a merge:\n    v.1.0.1\n");
        ReadVersion(git).ShouldBe("1.0.1");
        git.Exists("docs/release-notes/1.0.1.md").ShouldBeTrue();
        git.Repository.Head.FriendlyName.ShouldBe("main");
        git.Repository.Head.Tip.ShouldBe(commit);
    }

    [Fact]
    public async Task Release_OfAnotherVersion_IgnoresTheBranchOfTheOfferedOne()
    {
        using var git = CreateReleased("1.0.0", "v.1.0.0", "fix: a");
        git.Repository.CreateBranch("release/v.1.0.1");
        var console = new ScriptedConsole([.. ChangeVersionTo("1.0.2"), .. _releaseIt]);

        (await MrepoTool.RunAsync(git, ROOT, console, "release")).ShouldBe(ExitCodes.SUCCESS);

        ShouldBeReleased(git, "1.0.2", "v.1.0.2");
    }

    [Fact]
    public async Task Release_ForTheSecondTime_WorksWithoutTheOldBranch()
    {
        using var git = CreateReleased("1.0.0", "v.1.0.0", "fix: a");
        (await MrepoTool.RunAsync(git, ROOT, new ScriptedConsole(_releaseIt), "release")).ShouldBe(ExitCodes.SUCCESS);
        LibGit2Sharp.Commands.Checkout(git.Repository, "main");
        git.Commit("fix: b");
        (await MrepoTool.RunAsync(git, ROOT, new ScriptedConsole(_releaseIt), "release")).ShouldBe(ExitCodes.WARNING_ABORTED);

        git.Repository.Branches.Remove("release/v.1.0.1");
        (await MrepoTool.RunAsync(git, ROOT, new ScriptedConsole(_releaseIt), "release")).ShouldBe(ExitCodes.SUCCESS);

        ShouldBeReleased(git, "1.0.1", "v.1.0.1");
        git.Read("docs/release-notes/1.0.1.md").ShouldContain("- fix: b");
    }

    [Theory]
    [InlineData("1.0.0", "fix: a", "1.0.1")]
    [InlineData("1.0.3", "fix: a", "1.0.4")]
    [InlineData("0.1.0-alpha", "fix: a", "0.1.1-alpha")]
    [InlineData("1.0.0-beta.1", "fix: a", "1.0.1-beta.1")]
    [InlineData("1.0.0", "feat: a", "1.1.0")]
    [InlineData("1.0.0", "feat!: a", "2.0.0")]
    [InlineData("1.0", "fix: a", "1.0")]
    [InlineData("1.0", "feat: a", "1.1")]
    [InlineData("0.1-alpha", "feat!: a", "1.0")]
    public async Task UpdateVersion_OffersTheNextVersion(string versionFile, string change, string expected)
    {
        using var git = new GitSandbox(versionFile);
        git.Commit(change);
        var console = new ScriptedConsole(("Do you want to update 'version.json'", "y"), ("What is the final version", ENTER));

        (await MrepoTool.RunAsync(git, SHOP, console, "update", "version")).ShouldBe(ExitCodes.SUCCESS);

        console.Output.ShouldContain($"New version should be {expected}\n");
        ReadVersion(git).ShouldBe(expected);
    }

    [Theory]
    [InlineData("fix: a", "1.0.1")]
    [InlineData("feat: a", "1.1.0")]
    public async Task UpdateVersion_InTheRoot_CountsTheChangesOfAllSources(string change, string expected)
    {
        using var git = new GitSandbox("1.0.0");
        git.Commit(change);
        var console = new ScriptedConsole(("Do you want to update 'version.json'", "y"), ("What is the final version", ENTER));

        (await MrepoTool.RunAsync(git, ROOT, console, "update", "version")).ShouldBe(ExitCodes.SUCCESS);

        console.Output.ShouldContain($"New version should be {expected}\n");
        ReadVersion(git).ShouldBe(expected);
    }

    [Theory]
    [InlineData("y", "2.0.0")]
    [InlineData("n", "1.0")]
    public async Task UpdateVersion_TakesTheVersionOfTheCommandLine(string answer, string expected)
    {
        using var git = new GitSandbox("1.0");
        var console = new ScriptedConsole(("Do you want to update 'version.json'", answer));

        (await MrepoTool.RunAsync(git, SHOP, console, "update", "version", "2.0.0")).ShouldBe(ExitCodes.SUCCESS);

        console.Output.ShouldContain("New version will be 2.0.0 (currently 1.0)");
        ReadVersion(git).ShouldBe(expected);
    }

    [Theory]
    [InlineData("1.0")]
    [InlineData(null)]
    public async Task UpdateVersion_ToTheSameText_LeavesTheFileAlone(string? argument)
    {
        const string VERSION_FILE = """
            {
              // the main version
              "version": "1.0"
            }
            """;
        using var git = new GitSandbox(null);
        git.Write("version.json", VERSION_FILE);
        git.Commit("feat: a");
        git.Commit("fix: a");
        var update = ("Do you want to update 'version.json'", "y");
        var console = argument is null
            ? new ScriptedConsole(update, ("What is the final version", ENTER))
            : new ScriptedConsole(update);
        string[] arguments = argument is null ? ["update", "version"] : ["update", "version", argument];

        (await MrepoTool.RunAsync(git, ROOT, console, arguments)).ShouldBe(ExitCodes.SUCCESS);

        git.Read("version.json").ShouldBe(VERSION_FILE);
    }

    [Theory]
    [InlineData("""{ "version": "1.0-beta.{height}" }""", "1.0-beta.{height}")]
    [InlineData("""{ "version": 1.0 }""", "1.0")]
    [InlineData("""{ "version": null, "inherit": true }""", "1.1")]
    [InlineData("""{ "inherit": true }""", "1.1")]
    public async Task UpdateVersion_ShowsAndReplacesTheVersionOfTheFile(string versionFile, string currentVersion)
    {
        using var git = new GitSandbox("1.1");
        git.Write(SHOP_VERSION_FILE, versionFile);
        var console = new ScriptedConsole(("version file", "y"));

        (await MrepoTool.RunAsync(git, SHOP, console, "update", "version", "2.0")).ShouldBe(ExitCodes.SUCCESS);

        console.Output.ShouldContain($"New version will be 2.0 (currently {currentVersion})");
        ReadVersion(git, SHOP_VERSION_FILE).ShouldBe("2.0");
    }

    [Theory]
    [InlineData("docs: a", "2.5")]
    [InlineData("feat: a", "2.6")]
    public async Task UpdateVersion_OfAVersionWithoutQuotes_WritesItAsText(string change, string expected)
    {
        using var git = new GitSandbox(null);
        git.Write("version.json", """{ "version": 2.5 }""");
        git.Commit("feat: a");
        git.Commit(change);
        var console = new ScriptedConsole(("Do you want to update 'version.json'", "y"), ("What is the final version", ENTER));

        (await MrepoTool.RunAsync(git, ROOT, console, "update", "version")).ShouldBe(ExitCodes.SUCCESS);

        ReadVersion(git).ShouldBe(expected);
    }

    [Fact]
    public async Task UpdateVersion_WithoutAVersionFile_HasNothingToDo()
    {
        using var git = new GitSandbox(null);
        var console = new ScriptedConsole();

        (await MrepoTool.RunAsync(git, SHOP, console, "update", "version", "2.0")).ShouldBe(ExitCodes.WARNING_NO_WORK_NEEDED);

        console.Output.ShouldContain("There is no version file in the current location");
        git.Exists("version.json").ShouldBeFalse();
    }

    [Theory]
    [InlineData(ROOT)]
    [InlineData(SHOP)]
    public async Task NewVersion_WithoutAVersionFileInTheRoot_AsksForItFirst(string folder)
    {
        using var git = new GitSandbox(null);
        var console = new ScriptedConsole();

        (await MrepoTool.RunAsync(git, folder, console, "new", "version", "2.0")).ShouldBe(ExitCodes.WARNING_NO_WORK_NEEDED);

        console.Output.ShouldContain("There is no version file in the mono-repository yet.");
        git.Exists($"{folder}/version.json").ShouldBeFalse();
    }

    [Theory]
    [InlineData("update", "nonsense")]
    [InlineData("update", "")]
    [InlineData("update", " ")]
    [InlineData("new", "nonsense")]
    [InlineData("new", "")]
    [InlineData("new", " ")]
    public async Task ATextOfTheCommandLineThatIsNoVersion_IsRefused(string command, string text)
    {
        using var git = new GitSandbox("1.0");
        var console = new ScriptedConsole();

        (await MrepoTool.RunAsync(git, SHOP, console, command, "version", text)).ShouldBe(ExitCodes.ERROR_WRONG_INPUT);

        console.Output.ShouldContain($"'{text}' is not a version.");
        ReadVersion(git).ShouldBe("1.0");
        git.Exists(SHOP_VERSION_FILE).ShouldBeFalse();
    }

    [Theory]
    [InlineData("1.0", ENTER, "1.0")]
    [InlineData("1.0.0", ENTER, "1.0.0")]
    [InlineData("1.0", "2.1", "2.1")]
    public async Task NewVersion_WritesTheAnswer(string versionFile, string answer, string expected)
    {
        using var git = new GitSandbox(versionFile);
        var console = new ScriptedConsole(("Do you want to create", "y"), ("What is the initial version", answer), ("hierarchical", "n"));

        (await MrepoTool.RunAsync(git, SHOP, console, "new", "version")).ShouldBe(ExitCodes.SUCCESS);

        ReadVersion(git, SHOP_VERSION_FILE).ShouldBe(expected);
    }

    [Fact]
    public async Task NewVersion_NextToAVersionFile_ShowsItsVersion()
    {
        using var git = new GitSandbox("1.0");
        var console = new ScriptedConsole();

        (await MrepoTool.RunAsync(git, ROOT, console, "new", "version")).ShouldBe(ExitCodes.WARNING_NO_WORK_NEEDED);

        console.Output.ShouldContain("There is already a version file at the current location with version 1.0.\n");
    }

    [Fact]
    public async Task NewVersion_TakesTheVersionOfTheCommandLine()
    {
        using var git = new GitSandbox("1.0");
        var console = new ScriptedConsole(("Do you want to create", "y"), ("hierarchical", "n"));

        (await MrepoTool.RunAsync(git, SHOP, console, "new", "version", "2.0.0")).ShouldBe(ExitCodes.SUCCESS);

        ReadVersion(git, SHOP_VERSION_FILE).ShouldBe("2.0.0");
    }

    [Fact]
    public async Task NewProject_WritesTheAnswer()
    {
        using var git = new GitSandbox("1.0");
        var console = new ScriptedConsole(("Do you want to set a custom versioning", "y"), ("What is the initial version", "2.1"));

        (await MrepoTool.RunAsync(git, SHOP, console, "new", "project", "Web")).ShouldBe(ExitCodes.SUCCESS);

        ReadVersion(git, "src/Shop/Web/version.json").ShouldBe("2.1");
    }

    [Fact]
    public async Task NewWorkstead_AsksAgainForAVersion()
    {
        using var git = new GitSandbox("1.0");
        var console = new ScriptedConsole(
            ("Do you want to prepare new version file", "y"),
            ("What is the initial version", "nonsense"),
            ("What is the initial version", "2.1"),
            ("hierarchical", "y"));

        (await MrepoTool.RunAsync(git, ROOT, console, "new", "workstead", "Office")).ShouldBe(ExitCodes.SUCCESS);

        console.Refusals.ShouldHaveSingleItem().ShouldStartWith("'nonsense' is not a version.");
        ReadVersion(git, "src/Office/version.json").ShouldBe("2.1");
    }

    [Theory]
    [InlineData("""{ "version": "2.0-beta.1" }""", "2.0-beta.1 (src/Shop/version.json)")]
    [InlineData("""{ "inherit": true }""", "1.0 (src/Shop/version.json)")]
    [InlineData(null, "1.0 (version.json)")]
    public async Task ShowVersions_ShowsTheNearestVersion(string? versionFile, string expected)
    {
        using var git = new GitSandbox("1.0");

        if (versionFile is not null)
        {
            git.Write(SHOP_VERSION_FILE, versionFile);
        }

        var console = new ScriptedConsole();

        (await MrepoTool.RunAsync(git, SHOP, console, "show", "versions")).ShouldBe(ExitCodes.SUCCESS);

        console.Output.Replace('\\', '/').ShouldContain($"Defined version:       {expected}");
    }

    private static GitSandbox CreateReleased(string versionFile, string tag, string change)
    {
        var git = new GitSandbox(versionFile);
        git.Repository.ApplyTag(tag);
        git.Commit(change);
        return git;
    }

    /// <summary>
    /// Creates a repository where the root and the workstead can be released as 1.0.1.
    /// </summary>
    private static GitSandbox CreateReleasedWithShop()
    {
        var git = new GitSandbox("1.0.0");
        git.Write(SHOP_VERSION_FILE, """{ "version": "1.0.0" }""");
        git.Commit("docs: a");
        git.Repository.ApplyTag("v.1.0.0");
        git.Repository.ApplyTag("Shop/v.1.0.0");
        git.Commit("fix: a");
        return git;
    }

    private static GitSandbox CreateReleasedTwoBetas()
    {
        var git = CreateReleased("2.0.0-beta.2", "v.1.0.3", "feat!: in the first beta");
        git.Repository.ApplyTag("v.2.0.0-beta.1");
        git.Commit("fix: in the second beta");
        git.Repository.ApplyTag("v.2.0.0-beta.2");
        git.Commit("fix: after the betas");
        return git;
    }

    /// <summary>
    /// Releases a breaking change for each tag in the branch 'next' and goes back to 'main'.
    /// </summary>
    private static void TagInAnotherBranch(GitSandbox git, params string[] tags)
    {
        LibGit2Sharp.Commands.Checkout(git.Repository, git.Repository.CreateBranch("next"));

        foreach (var tag in tags)
        {
            git.Commit("feat!: in the beta");
            git.Repository.ApplyTag(tag);
        }

        LibGit2Sharp.Commands.Checkout(git.Repository, "main");
    }

    private static void MergeTheOtherBranch(GitSandbox git, DateTimeOffset? date = null)
    {
        var author = git.Repository.Head.Tip.Author;
        var signature = new Signature(author.Name, author.Email, date ?? author.When);
        git.Repository.Merge("next", signature, new MergeOptions { FastForwardStrategy = FastForwardStrategy.NoFastForward });
    }

    private static void ShouldBeReleased(GitSandbox git, string expectedVersion, string expectedTag)
    {
        ReadReleasedVersion(git).ShouldBe(expectedVersion);
        git.Repository.RetrieveStatus().IsDirty.ShouldBeFalse();
        git.Repository.Head.FriendlyName.ShouldBe($"release/{expectedTag}");
        git.Repository.Head.Tip.MessageShort.ShouldBe($"release: release of {expectedTag}");
        git.Exists($"docs/release-notes/{expectedTag[2..]}.md").ShouldBeTrue();
    }

    private static (string Question, string Answer)[] ChangeVersionTo(string version) =>
    [
        ("Please pick what to do next", "change version"),
        ("Please provide new version", version),
    ];

    private static string? ReadVersion(GitSandbox git, string path = "version.json") => ParseVersion(git.Read(path));

    /// <summary>
    /// Reads the version from the release commit, not from the folder.
    /// </summary>
    private static string? ReadReleasedVersion(GitSandbox git, string path = "version.json") =>
        ParseVersion(git.Repository.Head.Tip[path].Target.ShouldBeOfType<Blob>().GetContentText());

    private static string? ParseVersion(string versionFile)
    {
        using var document = JsonDocument.Parse(versionFile);
        return document.RootElement.GetProperty("version").GetString();
    }
}
