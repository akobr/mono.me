using _42.Monorepo.Cli.Git;
using _42.Monorepo.Cli.UnitTests.Testing;
using LibGit2Sharp;
using Shouldly;
using Xunit;

namespace _42.Monorepo.Cli.UnitTests.Git;

/// <summary>
/// The search of the release commits in real histories.
/// </summary>
public class ReleaseCommitsTests
{
    private const string FIRST = "release: release of Shop/v.1.0.0";
    private const string SECOND = "release: release of Shop/v.1.1.0";

    /// <summary>
    /// The release branch was created before the first release got to main, and its commits have older dates.
    /// </summary>
    [Fact]
    public void AMergedRelease_ComesBeforeTheOnesItFollows()
    {
        using var git = new GitSandbox("1.0");
        var start = git.Repository.Head.Tip;
        git.Commit(FIRST, new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero));
        var first = git.Repository.Head.Tip;
        var second = CreateCommit(git, SECOND, new DateTimeOffset(2026, 2, 1, 0, 0, 0, TimeSpan.Zero), first);
        var merge = CreateCommit(git, "Merge pull request #2", new DateTimeOffset(2026, 7, 1, 0, 0, 0, TimeSpan.Zero), first, second);

        Find(git, merge).ShouldBe([(second.Sha, "Shop/v.1.1.0"), (first.Sha, "Shop/v.1.0.0")]);
        Find(git, start).ShouldBeEmpty();
    }

    [Fact]
    public void ARelease_IsFoundBehindManyCommits()
    {
        using var git = new GitSandbox("1.0");
        git.Commit(FIRST);
        var release = git.Repository.Head.Tip;
        git.CommitMany("fix: a", 250);

        Find(git, git.Repository.Head.Tip).ShouldBe([(release.Sha, "Shop/v.1.0.0")]);
    }

    [Fact]
    public void ARevertedRelease_IsLeftOut()
    {
        using var git = new GitSandbox("1.0");
        git.Commit(FIRST);
        var first = git.Repository.Head.Tip;
        git.Commit(SECOND);
        var second = git.Repository.Head.Tip;
        git.Commit($"Revert \"{SECOND}\"\n\nThis reverts commit {second.Sha}.");
        var revert = git.Repository.Head.Tip;

        Find(git, revert).ShouldBe([(first.Sha, "Shop/v.1.0.0")]);

        // The revert is taken back, so the release is there again.
        git.Commit($"Reapply \"{SECOND}\"\n\nThis reverts commit {revert.Sha}.");
        Find(git, git.Repository.Head.Tip).Select(release => release.Tag).ShouldBe(["Shop/v.1.1.0", "Shop/v.1.0.0"]);
    }

    private static List<(string Commit, string Tag)> Find(GitSandbox git, Commit head)
    {
        return git.Repository.GetReleaseCommits(head).Select(release => (release.Commit.Sha, release.Tag)).ToList();
    }

    private static Commit CreateCommit(GitSandbox git, string message, DateTimeOffset date, params Commit[] parents)
    {
        var signature = new Signature("Test", "test@example.com", date);
        return git.Repository.ObjectDatabase.CreateCommit(signature, signature, message, parents[0].Tree, parents, prettifyMessage: false);
    }
}
