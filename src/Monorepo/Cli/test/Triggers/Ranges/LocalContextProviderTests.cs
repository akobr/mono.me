using _42.Monorepo.Cli.Triggers;
using _42.Monorepo.Cli.Triggers.Ranges;
using _42.Monorepo.Cli.UnitTests.Triggers.Testing;
using LibGit2Sharp;
using Shouldly;
using Xunit;

namespace _42.Monorepo.Cli.UnitTests.Triggers.Ranges;

public sealed class LocalContextProviderTests : IDisposable
{
    private readonly GitSandbox _git = new();
    private readonly LocalContextProvider _provider = new();

    public void Dispose()
    {
        _git.Dispose();
    }

    [Fact]
    public void ABranchIsPlannedAsAPullRequest()
    {
        var main = _git.Commit("first", ("a.txt", "1"));
        _git.Checkout("feat/a", isNew: true);
        var head = _git.Commit("feat: a", ("a.txt", "2"));

        var context = _provider.GetContext(_git.Repository, null);

        context.Kind.ShouldBe(TriggerKind.PullRequest);
        context.Source.ShouldBe("feat/a");
        context.Target.ShouldBe("main");
        context.IsLocal.ShouldBeTrue();
        context.Range.ShouldBe(new CommitRange(main.Sha, head.Sha));
        context.Notes.ShouldBeEmpty();
    }

    [Fact]
    public void TheDefaultBranchIsPlannedAsAPush()
    {
        var pushed = _git.Commit("first", ("a.txt", "1"));
        _git.Repository.Refs.Add("refs/remotes/origin/main", pushed.Id);
        var head = _git.Commit("feat: a", ("a.txt", "2"));

        var context = _provider.GetContext(_git.Repository, null);

        context.Kind.ShouldBe(TriggerKind.Push);
        context.Branch.ShouldBe("main");
        context.Range.ShouldBe(new CommitRange(pushed.Sha, head.Sha));
    }

    [Fact]
    public void TheFirstPushOfTheDefaultBranchStartsEverything()
    {
        // The only branch to compare with would be the checked-out one.
        _git.Commit("first", ("a.txt", "1"));
        var head = _git.Commit("feat: a", ("a.txt", "2"));

        var context = _provider.GetContext(_git.Repository, null);

        context.Kind.ShouldBe(TriggerKind.Push);
        context.Branch.ShouldBe("main");
        context.IsLocal.ShouldBeTrue();
        context.Range.ShouldBe(new CommitRange(null, head.Sha) { UnknownReason = "there is no 'origin/main' to compare with" });
    }

    [Fact]
    public void ADefaultBranchBehindItsRemoteShowsItsOwnCommits()
    {
        var common = _git.Commit("first", ("a.txt", "1"));
        _git.Checkout("other", isNew: true);
        var pushed = _git.Commit("feat: other", ("b.txt", "1"));
        _git.Repository.Refs.Add("refs/remotes/origin/main", pushed.Id);
        _git.Checkout("main");
        var head = _git.Commit("feat: a", ("a.txt", "2"));

        var context = _provider.GetContext(_git.Repository, null);

        context.Kind.ShouldBe(TriggerKind.Push);
        context.Range.ShouldBe(new CommitRange(common.Sha, head.Sha) { KnownCommit = pushed.Sha });
        context.Notes.Single().ShouldStartWith("'origin/main' has commits that 'main' does not have, and they are not in the plan.");
    }

    [Fact]
    public void TheHeadOfTheRemoteNamesTheDefaultBranch()
    {
        var first = _git.Commit("first", ("a.txt", "1"));
        _git.Repository.Refs.Add("refs/remotes/origin/main", first.Id);
        _git.Repository.Refs.Add("refs/remotes/origin/develop", first.Id);
        _git.Repository.Refs.Add("refs/remotes/origin/HEAD", "refs/remotes/origin/develop");

        _provider.GetContext(_git.Repository, null).Target.ShouldBe("develop");
    }

    [Theory]
    [InlineData("feat/base", "feat/base")]
    [InlineData("refs/heads/feat/base", "feat/base")]
    [InlineData("origin/feat/base", "feat/base")]
    [InlineData("refs/remotes/origin/feat/base", "feat/base")]
    [InlineData("heads/feat/base", "feat/base")]
    [InlineData("remotes/origin/feat/base", "feat/base")]
    [InlineData("refs/tags/v1", "main")]
    [InlineData("feat/top~1", "main")]
    [InlineData("v1", "main")]
    [InlineData("HEAD~1", "main")]
    public void ABaseCanBeAnyRevision(string revision, string expectedTarget)
    {
        _git.Commit("first", ("a.txt", "1"));
        _git.Checkout("feat/base", isNew: true);
        var middle = _git.Commit("feat: base", ("b.txt", "1"));

        _git.Repository.Network.Remotes.Add("origin", "https://example.com/repository.git");
        _git.Repository.Refs.Add("refs/remotes/origin/feat/base", middle.Id);

        // An annotated tag is an object of its own, and no commit.
        _git.Repository.Tags.Add("v1", middle, new Signature("Test", "test@example.com", DateTimeOffset.UnixEpoch), "version 1");
        _git.Checkout("feat/top", isNew: true);
        var head = _git.Commit("feat: top", ("c.txt", "1"));

        var context = _provider.GetContext(_git.Repository, revision);

        context.Target.ShouldBe(expectedTarget);
        context.Range.ShouldBe(new CommitRange(middle.Sha, head.Sha));
    }

    [Fact]
    public void ABranchCanHaveANameOfZeros()
    {
        // Only a whole hash of zeros is no commit.
        var first = _git.Commit("first", ("a.txt", "1"));
        _git.Checkout("0", isNew: true);
        _git.Checkout("feat/top", isNew: true);
        var head = _git.Commit("feat: top", ("b.txt", "1"));

        var context = _provider.GetContext(_git.Repository, "0");

        context.Target.ShouldBe("0");
        context.Range.ShouldBe(new CommitRange(first.Sha, head.Sha));
        Should.Throw<TriggerException>(() => _provider.GetContext(_git.Repository, new string('0', 40)));
    }

    [Fact]
    public void TheHeadAsTheBaseHasNoChanges()
    {
        var head = _git.Commit("first", ("a.txt", "1"));

        _provider.GetContext(_git.Repository, "HEAD").Range.ShouldBe(new CommitRange(head.Sha, head.Sha));
    }

    [Fact]
    public void AnUnknownBaseIsRefused()
    {
        _git.Commit("first", ("a.txt", "1"));

        Should.Throw<TriggerException>(() => _provider.GetContext(_git.Repository, "no-such-branch"))
            .Message.ShouldBe("'no-such-branch' is no commit of this repository.");
    }

    [Fact]
    public void ABaseWithoutACommonCommitIsRefused()
    {
        _git.Commit("first", ("a.txt", "1"));
        _git.Repository.Refs.UpdateTarget("HEAD", "refs/heads/orphan");
        _git.Commit("other root", ("a.txt", "2"));

        Should.Throw<TriggerException>(() => _provider.GetContext(_git.Repository, null))
            .Message.ShouldContain("have no commit in common");
    }

    [Fact]
    public void AnUnrelatedRemoteIsRefusedByItsName()
    {
        // A repository that was created with a readme on GitHub and with 'git init' here.
        _git.Repository.Refs.UpdateTarget("HEAD", "refs/heads/readme");
        _git.Repository.Refs.Add("refs/remotes/origin/main", _git.Commit("readme", ("readme.md", "1")).Id);
        _git.Repository.Refs.UpdateTarget("HEAD", "refs/heads/main");
        _git.Commit("first", ("a.txt", "1"));

        Should.Throw<TriggerException>(() => _provider.GetContext(_git.Repository, null))
            .Message.ShouldBe("HEAD and 'origin/main' have no commit in common.");
    }

    [Fact]
    public void UncommittedChangesAreANote()
    {
        _git.Commit("first", ("a.txt", "1"));
        File.WriteAllText(Path.Combine(_git.Path, "a.txt"), "2");

        _provider.GetContext(_git.Repository, null).Notes.Single().ShouldStartWith("There are uncommitted changes.");
    }

    [Theory]
    [InlineData("new.txt", true)]
    [InlineData("new.log", false)]
    public void ANewFileIsANoteUnlessGitIgnoresIt(string file, bool expected)
    {
        _git.Commit("first", (".gitignore", "*.log"));
        File.WriteAllText(Path.Combine(_git.Path, file), "1");

        (_provider.GetContext(_git.Repository, null).Notes.Count > 0).ShouldBe(expected);
    }

    [Fact]
    public void BranchesMergedIntoEachOtherCountOnlyTheirOwnCommits()
    {
        _git.Commit("first", ("a.txt", "1"));
        _git.Checkout("feat/a", isNew: true);
        _git.Commit("feat: 1", ("b.txt", "1"));
        _git.Checkout("main");
        _git.Commit("fix: main", ("c.txt", "1"));

        // Each branch gets the other one as it was before the merge, so both commits are where they left each other.
        var intoFeature = _git.Merge("main", "feat/a");
        var intoMain = _git.Merge("feat/a", "main");
        _git.Repository.Reset(ResetMode.Hard, intoMain);
        _git.Checkout("feat/a");
        _git.Repository.Reset(ResetMode.Hard, intoFeature);
        _git.Commit("feat: 2", ("d.txt", "1"));

        var context = _provider.GetContext(_git.Repository, null);
        var changes = new ChangeDetector().Detect(_git.Repository, context.Range);

        changes.Commits.Select(commit => commit.Subject.Split(' ')[0]).ShouldBe(["feat:", "Merge"]);
        context.Notes.Single().ShouldContain("were merged into each other");
    }

    [Fact]
    public void AnEmptyRepositoryIsRefused()
    {
        Should.Throw<TriggerException>(() => _provider.GetContext(_git.Repository, null))
            .Message.ShouldBe("The repository has no commit yet.");
    }
}
