using _42.Monorepo.Cli.Triggers;
using _42.Monorepo.Cli.Triggers.Ranges;
using _42.Monorepo.Cli.UnitTests.Triggers.Testing;
using LibGit2Sharp;
using Shouldly;
using Xunit;

namespace _42.Monorepo.Cli.UnitTests.Triggers.Ranges;

public sealed class GitHubActionsContextProviderTests : IDisposable
{
    private static readonly string Zeros = new('0', 40);

    private readonly GitSandbox _git = new();

    public void Dispose()
    {
        _git.Dispose();
    }

    [Fact]
    public void APullRequestHasOnlyItsOwnChanges()
    {
        _git.Commit("first", ("a.txt", "1"), ("b.txt", "1"));
        _git.Checkout("feat/a", isNew: true);
        _git.Commit("feat: a", ("a.txt", "2"));
        var last = _git.Commit("feat: b", ("c.txt", "1"));

        // The target moved on after the branch was created.
        _git.Checkout("main");
        var target = _git.Commit("fix: main", ("b.txt", "2"));
        var merge = _git.CheckoutPullRequest("feat/a", "main");

        var context = GitHubRun.PullRequest(merge.Sha, "feat/a", "main").CreateProvider().GetContext(_git.Repository, null);

        context.Kind.ShouldBe(TriggerKind.PullRequest);
        context.Source.ShouldBe("feat/a");
        context.Target.ShouldBe("main");
        context.Range.ShouldBe(new CommitRange(target.Sha, merge.Sha) { LastCommit = last.Sha });

        var changes = new ChangeDetector().Detect(_git.Repository, context.Range);
        changes.Files.ShouldBe(["a.txt", "c.txt"]);
        changes.Commits.Select(commit => commit.Subject).ShouldBe(["feat: b", "feat: a"]);
    }

    [Fact]
    public void APullRequestNeedsItsMergeCommit()
    {
        var commit = _git.Commit("first", ("a.txt", "1"));

        Should.Throw<TriggerException>(() => GitHubRun.PullRequest(commit.Sha, "feat/a", "main").CreateProvider().GetContext(_git.Repository, null))
            .Message.ShouldContain("is not the merge commit");
    }

    [Fact]
    public void AnotherCommitThanTheOneOfTheRunIsRefused()
    {
        var first = _git.Commit("first", ("a.txt", "1"));
        _git.Commit("second", ("a.txt", "2"));

        Should.Throw<TriggerException>(() => GitHubRun.Push(Zeros, first.Sha).CreateProvider().GetContext(_git.Repository, null))
            .Message.ShouldContain("but the workflow runs for");
    }

    [Fact]
    public void APushHasTheCommitsSinceTheLastOne()
    {
        var before = _git.Commit("first", ("a.txt", "1"));
        _git.Commit("feat: a", ("a.txt", "2"));
        var after = _git.Commit("feat: b", ("b.txt", "1"));

        var context = GitHubRun.Push(before.Sha, after.Sha).CreateProvider().GetContext(_git.Repository, null);

        context.Kind.ShouldBe(TriggerKind.Push);
        context.Branch.ShouldBe("main");
        context.Range.ShouldBe(new CommitRange(before.Sha, after.Sha));
    }

    [Fact]
    public void AMergedPullRequestCountsWithAllItsCommits()
    {
        var before = _git.Commit("first", ("a.txt", "1"));
        _git.Checkout("feat/a", isNew: true);
        _git.Commit("feat: a", ("a.txt", "2"));
        _git.Checkout("main");
        var merge = _git.CheckoutPullRequest("feat/a", "main");

        var context = GitHubRun.Push(before.Sha, merge.Sha).CreateProvider().GetContext(_git.Repository, null);
        var changes = new ChangeDetector().Detect(_git.Repository, context.Range);

        changes.Files.ShouldBe(["a.txt"]);
        changes.Commits.Count.ShouldBe(2);
        changes.Commits[0].Files.ShouldBeEmpty();
        changes.FindCommitOf("a.txt").ShouldNotBeNull().Subject.ShouldBe("feat: a");
    }

    [Fact]
    public void ANewBranchIsComparedWithTheDefaultBranch()
    {
        var main = _git.Commit("first", ("a.txt", "1"));
        _git.Checkout("release/1", isNew: true);
        var head = _git.Commit("fix: a", ("a.txt", "2"));

        var context = GitHubRun.Push(Zeros, head.Sha, "refs/heads/release/1").CreateProvider().GetContext(_git.Repository, null);

        context.Branch.ShouldBe("release/1");
        context.Range.ShouldBe(new CommitRange(main.Sha, head.Sha));
        context.Notes.Single().ShouldContain("the branch 'release/1' is new");
    }

    [Fact]
    public void ARewrittenBranchIsComparedWithTheDefaultBranch()
    {
        var main = _git.Commit("first", ("a.txt", "1"));
        _git.Checkout("release/1", isNew: true);
        var before = _git.Commit("fix: a", ("a.txt", "2"));
        _git.Repository.Reset(ResetMode.Hard, main);
        var head = _git.Commit("fix: b", ("a.txt", "3"));

        var context = GitHubRun.Push(before.Sha, head.Sha, "refs/heads/release/1").CreateProvider().GetContext(_git.Repository, null);

        context.Range.ShouldBe(new CommitRange(main.Sha, head.Sha));
        context.Notes.Single().ShouldBe($"The changes since 'main' count, because the history of 'release/1' was rewritten: {before.Sha[..7]} is not in it any more.");
    }

    [Fact]
    public void ANewBranchMergedWithTheDefaultBranchCountsOnlyItsOwnCommits()
    {
        _git.Commit("first", ("a.txt", "1"));
        _git.Checkout("release/1", isNew: true);
        _git.Commit("fix: 1", ("b.txt", "1"));
        _git.Checkout("main");
        _git.Commit("feat: main", ("c.txt", "1"));
        var intoRelease = _git.Merge("main", "release/1");
        _git.Repository.Reset(ResetMode.Hard, _git.Merge("release/1", "main"));
        _git.Checkout("release/1");
        _git.Repository.Reset(ResetMode.Hard, intoRelease);
        var head = _git.Commit("fix: 2", ("d.txt", "1"));

        var context = GitHubRun.Push(Zeros, head.Sha, "refs/heads/release/1").CreateProvider().GetContext(_git.Repository, null);

        new ChangeDetector().Detect(_git.Repository, context.Range).Commits.Count.ShouldBe(2);
        context.Notes.Count.ShouldBe(2);
    }

    [Fact]
    public void TheFirstPushOfTheDefaultBranchHasAnUnknownRange()
    {
        var head = _git.Commit("first", ("a.txt", "1"));

        var context = GitHubRun.Push(Zeros, head.Sha).CreateProvider().GetContext(_git.Repository, null);

        context.Range.Base.ShouldBeNull();
        context.Range.UnknownReason.ShouldBe("the branch 'main' is new");

        var changes = new ChangeDetector().Detect(_git.Repository, context.Range);
        changes.UnknownReason.ShouldBe("the branch 'main' is new");
        changes.Commits.Single().Files.ShouldBe(["a.txt"]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ARewrittenDefaultBranchHasAnUnknownRange(bool isOldCommitKnown)
    {
        var first = _git.Commit("first", ("a.txt", "1"));
        var before = isOldCommitKnown ? _git.Commit("second", ("a.txt", "2")).Sha : new string('a', 40);
        _git.Repository.Reset(ResetMode.Hard, first);
        var head = _git.Commit("third", ("a.txt", "3"));

        var context = GitHubRun.Push(before, head.Sha).CreateProvider().GetContext(_git.Repository, null);

        context.Range.Base.ShouldBeNull();
        context.Range.UnknownReason.ShouldBe($"the history of 'main' was rewritten: {before[..7]} is not in it any more");
    }

    [Fact]
    public void ADeletedBranchHasNoChanges()
    {
        var head = _git.Commit("first", ("a.txt", "1"));

        var context = GitHubRun.Push(new string('a', 40), head.Sha, "refs/heads/old", deleted: true).CreateProvider().GetContext(_git.Repository, null);
        var changes = new ChangeDetector().Detect(_git.Repository, context.Range);

        changes.Files.ShouldBeEmpty();
        changes.Commits.ShouldBeEmpty();
        changes.UnknownReason.ShouldBeNull();
    }

    [Theory]
    [InlineData("workflow_dispatch")]
    [InlineData("pull_request_target")]
    [InlineData("schedule")]
    public void AnEventWithoutACommitIsRefused(string eventName)
    {
        var head = _git.Commit("first", ("a.txt", "1"));

        Should.Throw<TriggerException>(() => GitHubRun.Other(eventName, head.Sha).CreateProvider().GetContext(_git.Repository, null))
            .Message.ShouldContain($"'{eventName}' of GitHub Actions is not supported");
    }

    [Fact]
    public void ATagIsRefused()
    {
        var head = _git.Commit("first", ("a.txt", "1"));

        Should.Throw<TriggerException>(() => GitHubRun.Push(Zeros, head.Sha, "refs/tags/v1").CreateProvider().GetContext(_git.Repository, null))
            .Message.ShouldContain("refs/tags/v1");
    }

    [Fact]
    public void AShallowCloneIsRefused()
    {
        _git.Commit("first", ("a.txt", "1"));
        var head = _git.Commit("second", ("a.txt", "2"));
        File.WriteAllText(Path.Combine(_git.Path, ".git", "shallow"), head.Sha + "\n");
        using var repository = new Repository(_git.Path);

        Should.Throw<TriggerException>(() => GitHubRun.Push(Zeros, head.Sha).CreateProvider().GetContext(repository, null))
            .Message.ShouldContain("fetch-depth: 0");
    }

    [Fact]
    public void TheBaseIsDecidedByTheRun()
    {
        var head = _git.Commit("first", ("a.txt", "1"));

        Should.Throw<TriggerException>(() => GitHubRun.Push(Zeros, head.Sha).CreateProvider().GetContext(_git.Repository, "main"))
            .Message.ShouldContain("--base is only for a local run");
    }
}
