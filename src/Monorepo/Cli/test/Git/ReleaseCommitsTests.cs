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

    /// <summary>
    /// Both releases wait in their pull requests at the same time. The dates say when they were created, and not what was merged.
    /// </summary>
    [Fact]
    public void TheReleaseThatWasMergedLast_IsTheFirstOne()
    {
        using var git = new GitSandbox("1.0");
        var start = git.Repository.Head.Tip;
        var older = CreateCommit(git, FIRST, CreateDate(2), start);
        var newer = CreateCommit(git, SECOND, CreateDate(3), start);
        var firstMerge = CreateCommit(git, "Merge pull request #2", CreateDate(4), start, newer);
        var secondMerge = CreateCommit(git, "Merge pull request #1", CreateDate(5), firstMerge, older);
        var head = CreateCommit(git, "fix: a", CreateDate(6), secondMerge);

        Find(git, head).ShouldBe([(older.Sha, "Shop/v.1.0.0"), (newer.Sha, "Shop/v.1.1.0")]);
        Find(git, firstMerge).ShouldBe([(newer.Sha, "Shop/v.1.1.0")]);
    }

    /// <summary>
    /// 'git revert -m 1' names only the merge, and the release is one of the commits that it has brought in.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ARevertedMergeOfARelease_IsLeftOut(bool isRevertMerged)
    {
        using var git = new GitSandbox("1.0");
        var start = git.Repository.Head.Tip;
        var first = CreateCommit(git, FIRST, CreateDate(2), start);
        var second = CreateCommit(git, SECOND, CreateDate(3), start);
        var merge = CreateCommit(git, "Merge pull request #2", CreateDate(4), first, second);
        var revert = CreateCommit(
            git,
            $"Revert \"Merge pull request #2\"\n\nThis reverts commit {merge.Sha}, reversing\nchanges made to {first.Sha}.",
            CreateDate(5),
            merge);
        var head = isRevertMerged ? CreateCommit(git, "Merge pull request #3", CreateDate(6), merge, revert) : revert;

        Find(git, merge).ShouldBe([(second.Sha, "Shop/v.1.1.0"), (first.Sha, "Shop/v.1.0.0")]);
        Find(git, head).ShouldBe([(first.Sha, "Shop/v.1.0.0")]);

        // The revert is taken back, so the release is there again.
        var reapply = CreateCommit(git, $"Reapply it\n\nThis reverts commit {revert.Sha}.", CreateDate(7), head);
        Find(git, reapply).Select(release => release.Tag).ShouldBe(["Shop/v.1.1.0", "Shop/v.1.0.0"]);
    }

    /// <summary>
    /// GitHub can be set to give the title of the pull request to its merge commit, which has other changes of the branch too.
    /// </summary>
    [Fact]
    public void AMergeWithTheMessageOfItsRelease_IsNoReleaseItself()
    {
        using var git = new GitSandbox("1.0");
        var start = git.Repository.Head.Tip;
        var other = CreateCommit(git, "fix: in the meantime", CreateDate(2), start);
        var release = CreateCommit(git, FIRST, CreateDate(3), start);
        var merge = CreateCommit(git, $"{FIRST} (#2)", CreateDate(4), other, release);

        Find(git, merge).ShouldBe([(release.Sha, "Shop/v.1.0.0")]);

        var revert = CreateCommit(git, $"Revert it\n\nThis reverts commit {release.Sha}.", CreateDate(5), merge);
        Find(git, revert).ShouldBeEmpty();

        // The commits of this branch have other messages, so only the merge says that it is a release.
        var change = CreateCommit(git, "prepare it", CreateDate(5), merge);
        var onlyMerge = CreateCommit(git, SECOND, CreateDate(6), merge, change);

        Find(git, onlyMerge).ShouldBe([(onlyMerge.Sha, "Shop/v.1.1.0"), (release.Sha, "Shop/v.1.0.0")]);
    }

    /// <summary>
    /// The message can name a commit that the clone does not have.
    /// </summary>
    [Fact]
    public void ARevertOfAnUnknownMerge_DoesNotMatter()
    {
        using var git = new GitSandbox("1.0");
        git.Commit(FIRST);
        var (merge, parent) = (new string('a', 40), new string('b', 40));
        git.Commit($"Revert it\n\nThis reverts commit {merge}, reversing\nchanges made to {parent}.");

        Find(git, git.Repository.Head.Tip).Count.ShouldBe(1);
    }

    private static List<(string Commit, string Tag)> Find(GitSandbox git, Commit head)
    {
        return head.GetReleaseCommits().Select(release => (release.Commit.Sha, release.Tag)).ToList();
    }

    private static DateTimeOffset CreateDate(int month) => new(2026, month, 1, 0, 0, 0, TimeSpan.Zero);

    private static Commit CreateCommit(GitSandbox git, string message, DateTimeOffset date, params Commit[] parents)
    {
        var signature = new Signature("Test", "test@example.com", date);
        return git.Repository.ObjectDatabase.CreateCommit(signature, signature, message, parents[0].Tree, parents, prettifyMessage: false);
    }
}
