using _42.Monorepo.Cli.Triggers.Ranges;
using _42.Monorepo.Cli.UnitTests.Triggers.Testing;
using LibGit2Sharp;
using Shouldly;
using Xunit;

namespace _42.Monorepo.Cli.UnitTests.Triggers.Ranges;

public sealed class ChangeDetectorTests : IDisposable
{
    private readonly GitSandbox _git = new();

    public void Dispose()
    {
        _git.Dispose();
    }

    [Theory]
    [InlineData("true")]
    [InlineData("copies")]
    public void AMovedFileCountsInBothPlaces(string renames)
    {
        _git.Repository.Config.Set("diff.renames", renames);
        var text = string.Join('\n', Enumerable.Range(0, 100));
        var before = _git.Commit("first", ("src/A/file.txt", text));
        _git.Commit("refactor: move", ("src/A/file.txt", null), ("src/B/file.txt", text));

        var changes = Detect(before);

        changes.Files.ShouldBe(["src/A/file.txt", "src/B/file.txt"]);
        changes.Commits.Single().Files.ShouldBe(["src/A/file.txt", "src/B/file.txt"], ignoreOrder: true);
    }

    [Fact]
    public void ARevertedChangeIsNoChangedFile()
    {
        var before = _git.Commit("first", ("a.txt", "1"));
        _git.Commit("feat: x", ("a.txt", "2"));
        _git.Commit("revert: x", ("a.txt", "1"), ("é b.txt", "1"));

        var changes = Detect(before);

        changes.Files.ShouldBe(["é b.txt"]);
        changes.Commits.Select(commit => commit.Type).ShouldBe(["revert", "feat"]);
        changes.Commits[1].Files.ShouldBe(["a.txt"]);
    }

    [Fact]
    public void AnEmptyCommitKeepsItsMessage()
    {
        var before = _git.Commit("first", ("a.txt", "1"));
        _git.Commit("ci: build\n\nMrepo-Trigger: verify src/A");

        var changes = Detect(before);

        changes.Files.ShouldBeEmpty();
        changes.Commits.Single().Message.ShouldContain("Mrepo-Trigger: verify src/A");
        changes.Commits.Single().Subject.ShouldBe("ci: build");
    }

    [Theory]
    [InlineData("fix: a\r\n\r\nThe text.\r\n", "fix: a")]
    [InlineData("fix: a\r\nsecond line\r\n\r\nThe text.", "fix: a second line")]
    [InlineData("\n\n  fix: a \n\nThe text.", "fix: a")]
    public void TheSubjectIsTheFirstParagraph(string message, string expected)
    {
        var before = _git.Commit("first", ("a.txt", "1"));
        var signature = new Signature("Test", "test@example.com", DateTimeOffset.UnixEpoch);
        _git.Repository.Commit(message, signature, signature, new CommitOptions { AllowEmptyCommit = true, PrettifyMessage = false });

        var commit = Detect(before).Commits.Single();

        commit.Subject.ShouldBe(expected);
        commit.Type.ShouldBe("fix");
    }

    [Fact]
    public void AMergeHasOnlyTheFilesItChangedItself()
    {
        var before = _git.Commit("first", ("a.txt", "1"), ("b.txt", "1"));
        _git.Checkout("feat/a", isNew: true);
        var theirs = _git.Commit("feat: a", ("a.txt", "2"));
        _git.Checkout("main");
        var ours = _git.Commit("fix: b", ("b.txt", "2"));

        // A merge that also touches a third file, as one with a resolved conflict does.
        _git.Repository.Merge(theirs, new Signature("Test", "test@example.com", DateTimeOffset.UnixEpoch), new MergeOptions { CommitOnSuccess = false });
        _git.Commit("merge", ("c.txt", "1")).Parents.Select(parent => parent.Sha).ShouldBe([ours.Sha, theirs.Sha]);

        var changes = Detect(before);

        changes.Files.ShouldBe(["a.txt", "b.txt", "c.txt"]);
        changes.Commits[0].Files.ShouldBe(["c.txt"]);
    }

    [Fact]
    public void ALongRangeCanBeStopped()
    {
        var before = _git.Commit("first", ("a.txt", "1"));
        var last = _git.Commit("second", ("a.txt", "2"));

        Should.Throw<OperationCanceledException>(() =>
            new ChangeDetector().Detect(_git.Repository, new CommitRange(before.Sha, last.Sha), new CancellationToken(canceled: true)));
    }

    private ChangeSet Detect(Commit before)
    {
        return new ChangeDetector().Detect(_git.Repository, new CommitRange(before.Sha, _git.Head.Sha));
    }
}
