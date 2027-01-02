using _42.Monorepo.Cli.Extensions;
using _42.Monorepo.Cli.UnitTests.Testing;
using LibGit2Sharp;
using Shouldly;
using Xunit;

namespace _42.Monorepo.Cli.UnitTests.Extensions;

public class RepositoryExtensionsTests
{
    private const string BRANCH = "release/Shop/v.1.0.1";

    [Theory]

    // The same, above and below
    [InlineData("release/Shop/v.1.0.1", true)]
    [InlineData("release/Shop", true)]
    [InlineData("release", true)]
    [InlineData("release/Shop/v.1.0.1/fix", true)]
    [InlineData("release/Shop/v.1.0.1/fix/a", true)]

    // Similar names
    [InlineData("release/Shop/v.1.0", false)]
    [InlineData("release/Shop/v.1.0.1-beta.1", false)]
    [InlineData("release/Shop/v.1.0.10", false)]
    [InlineData("release/Shop-v.1.0.1", false)]
    [InlineData("release/Shop/v.1.0.0", false)]
    [InlineData("release/v.1.0.1", false)]
    [InlineData("releases", false)]
    [InlineData("Shop/v.1.0.1", false)]
    [InlineData("old/release/Shop/v.1.0.1", false)]
    public void GetBranchesInTheWayOf_ComparesWholePartsOfTheName(string existingBranch, bool isInTheWay)
    {
        using var git = new GitSandbox("1.0.0");
        git.Repository.CreateBranch(existingBranch);

        git.Repository.GetBranchesInTheWayOf(BRANCH).ShouldBe(isInTheWay ? [existingBranch] : []);

        // Git has to agree, otherwise the release crashes or stops for nothing.
        var creation = Record.Exception(() => git.Repository.CreateBranch(BRANCH));
        (creation is not null).ShouldBe(isInTheWay);
    }

    [Theory]
    [InlineData("Release/Shop/V.1.0.1")]
    [InlineData("RELEASE")]
    [InlineData("release/shop")]
    [InlineData("release/shop/v.1.0.1/fix")]
    public void GetBranchesInTheWayOf_IgnoresTheLetterCase_OnlyWhenTheFileSystemDoes(string existingBranch)
    {
        string[] expectedWithoutTheSetting = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? [existingBranch] : [];
        using var git = new GitSandbox("1.0.0");
        git.Repository.CreateBranch(existingBranch);

        git.Repository.Config.Set("core.ignorecase", true);
        git.Repository.GetBranchesInTheWayOf(BRANCH).ShouldBe([existingBranch]);

        git.Repository.Config.Set("core.ignorecase", false);
        git.Repository.GetBranchesInTheWayOf(BRANCH).ShouldBe(expectedWithoutTheSetting);

        git.Repository.Config.Unset("core.ignorecase");
        git.Repository.GetBranchesInTheWayOf(BRANCH).ShouldBe(expectedWithoutTheSetting);
    }

    /// <summary>
    /// A tool that syncs folders can leave such a copy. Git only warns about it.
    /// </summary>
    [Fact]
    public void GetBranchesInTheWayOf_IgnoresAFileThatIsNoBranch()
    {
        using var git = new GitSandbox("1.0.0");
        git.Write(".git/refs/heads/main 2", $"{git.Repository.Head.Tip.Sha}\n");

        git.Repository.GetBranchesInTheWayOf(BRANCH).ShouldBeEmpty();
    }

    [Fact]
    public void GetBranchesInTheWayOf_ListsAllBranchesBelow()
    {
        using var git = new GitSandbox("1.0.0");
        git.Repository.CreateBranch($"{BRANCH}/a");
        git.Repository.CreateBranch($"{BRANCH}/b");

        git.Repository.GetBranchesInTheWayOf(BRANCH).ShouldBe([$"{BRANCH}/a", $"{BRANCH}/b"], ignoreOrder: true);
    }

    [Fact]
    public void GetBranchesInTheWayOf_LooksOnlyAtLocalBranches()
    {
        using var git = new GitSandbox("1.0.0");
        var commit = git.Repository.Head.Tip.Id;
        git.Repository.Refs.Add($"refs/remotes/origin/{BRANCH}", commit);
        git.Repository.Refs.Add($"refs/tags/{BRANCH}", commit);

        git.Repository.GetBranchesInTheWayOf(BRANCH).ShouldBeEmpty();
    }
}
