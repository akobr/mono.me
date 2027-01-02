using _42.Monorepo.Cli.UnitTests.Testing;
using LibGit2Sharp;
using Shouldly;
using Xunit;
using GitCommands = LibGit2Sharp.Commands;

namespace _42.Monorepo.Cli.UnitTests.Commands.Release;

/// <summary>
/// The tag, the notes and the branch of a release without questions, when something else has the name already.
/// </summary>
[Collection(nameof(MrepoToolCollection))]
public class UnattendedReleaseNamesTests
{
    [Theory]
    [InlineData("Shop/v.1.0.1/x", "The tag 'Shop/v.1.0.1' cannot be created, because 'Shop/v.1.0.1/x' exists in this clone.")]
    [InlineData("shop/V.1.0.1/x", "The tag 'Shop/v.1.0.1' cannot be created, because 'shop/V.1.0.1/x' exists in this clone.")]
    public async Task ATagInTheWay_IsRefused(string tag, string message)
    {
        using var scenario = ReleaseScenario.CreateReleased("fix: a");
        scenario.Git.Repository.ApplyTag(tag);

        await scenario.ShouldStopAsync(ExitCodes.ERROR_WRONG_INPUT, message, "release", "--yes");
    }

    [Fact]
    public async Task ATagInTheWayOnTheRemote_IsRefused()
    {
        using var scenario = ReleaseScenario.CreateReleased("fix: a");
        scenario.Git.Remote.ApplyTag("Shop/v.1.0.1/x");

        await scenario.ShouldStopAsync(
            ExitCodes.ERROR_WRONG_INPUT, "The tag 'Shop/v.1.0.1' cannot be created, because 'Shop/v.1.0.1/x' exists on 'origin'.", "release", "--yes");
    }

    /// <summary>
    /// A tag in another branch, for a version that is not higher than the one here.
    /// </summary>
    [Fact]
    public async Task AnExistingTag_IsRefused()
    {
        using var scenario = ReleaseScenario.CreateReleased("fix: a");
        var repository = scenario.Git.Repository;
        GitCommands.Checkout(repository, repository.CreateBranch("next"));
        scenario.Git.Commit("fix: b");
        repository.ApplyTag("Shop/v.1.0.5");
        GitCommands.Checkout(repository, repository.Branches["main"]);
        scenario.Git.Push();

        await scenario.ShouldStopAsync(
            ExitCodes.ERROR_WRONG_INPUT, "The tag 'Shop/v.1.0.5' already exists in this clone.", "release", "--yes", "--version", "1.0.5");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ExistingNotes_AreNotOverwritten(bool isCommitted)
    {
        using var scenario = ReleaseScenario.CreateReleased("fix: a");
        scenario.Git.Write(ReleaseScenario.GetNotesPath("1.0.1"), "by hand");

        if (isCommitted)
        {
            scenario.Git.Commit("docs: notes");
            scenario.Git.Push();
        }

        await scenario.ShouldStopAsync(ExitCodes.ERROR_WRONG_INPUT, "The release notes 'docs/Shop/release-notes/1.0.1.md' already exist", "release", "--yes");
    }

    [Theory]
    [InlineData("release/Shop/v.1.0.1", "The branch 'release/Shop/v.1.0.1' already exists")]
    [InlineData("release", "The branch 'release/Shop/v.1.0.1' cannot be created, because 'release' exists")]
    [InlineData("release/Shop/v.1.0.1/fix", "The branch 'release/Shop/v.1.0.1' cannot be created, because 'release/Shop/v.1.0.1/fix' exists")]
    public async Task AReleaseBranchInTheWay_IsRefused(string branch, string message)
    {
        using var scenario = ReleaseScenario.CreateReleased("fix: a");
        scenario.Git.Repository.CreateBranch(branch);

        await scenario.ShouldStopAsync(ExitCodes.ERROR_WRONG_INPUT, $"{message} in this clone.", "release", "--yes", "--publish", "branch");

        // A pull request does not need the local branch.
        await scenario.ShouldPassAndChangeNothingAsync("release", "--dry-run", "--publish", "pr");
        scenario.Git.Push();
        await scenario.ShouldStopAsync(ExitCodes.ERROR_WRONG_INPUT, $"{message} on 'origin'.", "release", "--yes", "--publish", "pr");

        // A direct release needs none of them.
        await scenario.ShouldPassAndChangeNothingAsync("release", "--dry-run");
    }
}
