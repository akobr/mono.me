using _42.Monorepo.Cli.Triggers;
using _42.Monorepo.Cli.Triggers.History;
using _42.Monorepo.Cli.UnitTests.Triggers.Testing;
using LibGit2Sharp;
using Shouldly;
using Xunit;

namespace _42.Monorepo.Cli.UnitTests.Triggers.History;

public sealed class HistorySelectionTests : IDisposable
{
    private readonly HistorySandbox _shop = new();

    private GitSandbox Git => _shop.Git;

    public void Dispose()
    {
        _shop.Dispose();
    }

    [Fact]
    public void ARangeHasItsCommitsFromTheNewestToTheOldest()
    {
        var first = _shop.CommitShop();
        var second = _shop.Change("fix: 2", "a.txt");
        var third = _shop.Change("fix: 3", "a.txt");

        var history = _shop.Replay($"{first.Sha}..{third.Sha}");

        history.Steps.Select(step => (step.Base, step.Head)).ShouldBe([(second.Sha, third.Sha), (first.Sha, second.Sha)]);
        (history.From, history.To).ShouldBe((first.Sha, third.Sha));
        history.Replayed.ShouldBe(2);
        history.Notes.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("v1..main", "3 2")]
    [InlineData("v1..", "3 2")]
    [InlineData("..v1", "")]
    [InlineData("main~1..main", "3")]
    [InlineData("v1..heads/main", "3 2")]
    [InlineData("main..main", "")]
    public void AnyNameOfACommitIsAnEndOfTheRange(string range, string expected)
    {
        var first = _shop.CommitShop();
        Git.Repository.Tags.Add("v1", first, new Signature("Test", "test@example.com", DateTimeOffset.UnixEpoch), "version 1");
        _shop.Change("2", "a.txt");
        _shop.Change("3", "a.txt");

        GetSubjects(_shop.Replay(range)).ShouldBe(expected);
    }

    [Fact]
    public void OnlyTheCommitsAfterThePartingCount()
    {
        _shop.CommitShop();
        Git.Checkout("feat/a", isNew: true);
        _shop.Change("branch", "a.txt");
        Git.Checkout("main");
        _shop.Change("main", "b.txt");

        GetSubjects(_shop.Replay("main..feat/a")).ShouldBe("branch");
        GetSubjects(_shop.Replay("feat/a..main")).ShouldBe("main");
    }

    [Fact]
    public void AMergedBranchIsOneStep()
    {
        var first = _shop.CommitShop();
        Git.Checkout("feat/a", isNew: true);
        _shop.Change("feat: 1", "src/Shop/Web/a.cs");
        _shop.Change("feat: 2", "src/Shop/Api/a.cs");
        Git.Checkout("main");
        var before = _shop.Change("fix: main", "a.txt");
        var merged = _shop.MergeInto("feat/a");

        var history = _shop.Replay($"{first.Sha}..main");

        history.Steps.Select(step => step.Head).ShouldBe([merged.Sha, before.Sha]);
        history.Steps[0].Commits.Select(commit => commit.Subject.Split(' ')[0]).ShouldBe(["Merge", "feat:", "feat:"]);
        history.Steps[0].ChangedFiles.ShouldBe(["src/Shop/Api/a.cs", "src/Shop/Web/a.cs"]);
        history.Steps[0].Notes.ShouldBeEmpty();
    }

    [Fact]
    public void WhatTheBaseHasDoesNotCountInTheMergeThatBringsItIn()
    {
        // "Update branch" of a pull request.
        _shop.CommitShop();
        Git.Checkout("feat/a", isNew: true);
        _shop.Change("feat: 1", "src/Shop/Web/a.cs");
        Git.Checkout("main");
        _shop.Change("fix: api", "src/Shop/Api/a.cs");
        Git.Checkout("feat/a");
        _shop.MergeInto("main");

        var steps = _shop.Replay("main..feat/a").Steps;

        steps.Count.ShouldBe(2);
        steps[0].ChangedFiles.ShouldBeEmpty();
        steps[0].Started.ShouldBeEmpty();
        steps[0].Commits.Count.ShouldBe(1);
        steps[0].Notes.Single().ShouldBe("It merges 1 commit that 'main' already has. What it changed does not count here.");
        steps[1].ChangedFiles.ShouldBe(["src/Shop/Web/a.cs"]);
    }

    [Fact]
    public void WhatAPullBroughtInDoesNotCountEither()
    {
        _shop.CommitShop();
        Git.Checkout("other", isNew: true);
        _shop.Change("fix: other", "src/Shop/Api/a.cs");
        Git.Repository.Refs.Add("refs/remotes/origin/main", _shop.Change("fix: other 2", "src/Shop/Api/b.cs").Id);
        Git.Checkout("main");
        _shop.Change("feat: own", "src/Shop/Web/a.cs");
        _shop.MergeInto("other");

        var steps = _shop.Replay().Steps;

        steps.SelectMany(step => step.ChangedFiles).ShouldBe(["src/Shop/Web/a.cs"]);
        steps[0].Notes.Single().ShouldBe("It merges 2 commits that 'origin/main' already has. What they changed does not count here.");

        // The same as the plan of all of it.
        _shop.CreatePlan().ChangedFiles.ShouldBe(["src/Shop/Web/a.cs"]);
    }

    [Fact]
    public void AResolvedConflictCountsInTheMergeThatHasIt()
    {
        _shop.CommitShop();
        Git.Checkout("feat/a", isNew: true);
        var own = _shop.Change("feat: 1", "src/Shop/Web/a.cs");
        Git.Checkout("main");
        var other = _shop.Change("fix: 1", "src/Shop/Web/a.cs", "src/Shop/Api/a.cs");
        Git.Checkout("feat/a");

        var tree = TreeDefinition
            .From(other.Tree)
            .Add("src/Shop/Web/a.cs", Git.Repository.ObjectDatabase.CreateBlob(new MemoryStream("both"u8.ToArray())), Mode.NonExecutableFile);
        var signature = new Signature("Test", "test@example.com", DateTimeOffset.UnixEpoch);
        var merged = Git.Repository.ObjectDatabase.CreateCommit(signature, signature, "Merge", Git.Repository.ObjectDatabase.CreateTree(tree), [own, other], false);

        var step = _shop.Replay($"main..{merged.Sha}").Steps[0];

        step.Head.ShouldBe(merged.Sha);
        step.ChangedFiles.ShouldBe(["src/Shop/Web/a.cs"]);
    }

    [Fact]
    public void TheFirstCommitHasNothingBeforeIt()
    {
        // Another root, which the branch does not have.
        _shop.CommitShop();
        Git.Repository.Refs.UpdateTarget("HEAD", "refs/heads/orphan");
        var root = _shop.CommitShop();

        var step = _shop.Replay("main..orphan").Steps.Single();

        step.Base.ShouldBeNull();
        step.Head.ShouldBe(root.Sha);
        step.Plan!.UnknownRange.ShouldBe("there is no commit before it");
        step.Plan.Items.Count.ShouldBe(step.AllItems.Count);
        step.ChangedFiles.ShouldBe(["mrepo.json", "src/Shop/Api/Api.csproj", "src/Shop/Core/Core.csproj", "src/Shop/Web/Web.csproj"]);
    }

    [Fact]
    public void WithoutARangeItIsWhatTheDefaultBranchDoesNotHave()
    {
        _shop.CommitShop();
        Git.Checkout("feat/a", isNew: true);
        _shop.Change("feat: 1", "a.txt");

        var history = _shop.Replay();

        GetSubjects(history).ShouldBe("feat: 1");
        history.Notes.Single().ShouldStartWith("No range is given, so these are the commits that 'main' does not have.");
    }

    [Fact]
    public void WithoutARangeAnUnpushedCommitOfTheDefaultBranchIsAll()
    {
        Git.Repository.Refs.Add("refs/remotes/origin/main", _shop.CommitShop().Id);
        _shop.Change("feat: 1", "a.txt");

        var history = _shop.Replay();

        GetSubjects(history).ShouldBe("feat: 1");
        history.Notes.Single().ShouldContain("that 'origin/main' does not have");
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(50, 50)]
    [InlineData(52, 50)]
    public void WithoutARangeAndNothingNewItIsTheLastCommitsOfTheDefaultBranch(int count, int expected)
    {
        _shop.CommitShop();
        _shop.AddEmptyCommits(count - 1);

        var history = _shop.Replay();

        history.Replayed.ShouldBe(expected);
        history.Steps[^1].Commits[0].Subject.ShouldBe(count > expected ? $"fix: {count - expected}" : "feat: open the shop");
        history.From.ShouldBe(history.Steps[^1].Base);
        history.Notes.Single().ShouldBe("No range is given, and 'main' has nothing new, so these are its last commits, at most 50. Name others with <from>..<to>.");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnotherBranchWithNothingNewStaysEmpty(bool isDetached)
    {
        var first = _shop.CommitShop();

        if (isDetached)
        {
            LibGit2Sharp.Commands.Checkout(Git.Repository, first);
        }
        else
        {
            Git.Checkout("feat/a", isNew: true);
        }

        var history = _shop.Replay();

        history.Replayed.ShouldBe(0);
        history.Steps.ShouldBeEmpty();
        history.Notes.Single().ShouldStartWith("No range is given, and 'main' has all commits of HEAD.");
    }

    [Theory]
    [InlineData("main", "'main' is no range. Write 'main..HEAD'")]
    [InlineData("main...feat/a", "'main...feat/a' has three dots.")]
    [InlineData("main..nothing", "'nothing' is no commit of this repository.")]
    [InlineData("nothing..main", "'nothing' is no commit of this repository.")]
    [InlineData("main..feat/a..main", "'feat/a..main' is no commit of this repository.")]
    public void AWrongRangeIsRefused(string range, string expected)
    {
        _shop.CommitShop();
        Git.Checkout("feat/a", isNew: true);

        Should.Throw<TriggerException>(() => _shop.Replay(range)).Message.ShouldStartWith(expected);
    }

    [Fact]
    public void AnEmptyRepositoryIsRefused()
    {
        Should.Throw<TriggerException>(() => _shop.Replay()).Message.ShouldBe("The repository has no commit yet.");
        Should.Throw<TriggerException>(() => _shop.Replay("a..")).Message.ShouldBe("'a' is no commit of this repository.");
    }

    [Fact]
    public void AnUnknownDefaultBranchIsRefusedOnlyWhereItIsNeeded()
    {
        Git.Repository.Refs.UpdateTarget("HEAD", "refs/heads/develop");
        _shop.CommitShop();
        _shop.Change("fix: 1", "src/Shop/Api/a.cs");
        const string range = "HEAD~1..HEAD";

        Should.Throw<TriggerException>(() => _shop.Replay()).Message.ShouldEndWith("Name the commits and the branch: <from>..<to> --branch <name>.");
        Should.Throw<TriggerException>(() => _shop.Replay(range)).Message.ShouldEndWith("Name the branch: --branch <name>.");
        Should.Throw<TriggerException>(() => _shop.Replay(new HistoryRequest { Range = range, Kind = TriggerKind.PullRequest }))
            .Message.ShouldEndWith("Name the branch: --target <name>.");

        _shop.Replay(new HistoryRequest { Range = range, Branch = "main" }).Steps.Single().Started.Count.ShouldBe(2);
    }

    [Theory]
    [InlineData("main..@", "feat: 2")]
    [InlineData("@~1..", "feat: 2")]
    [InlineData("@^..@", "feat: 2")]
    [InlineData("@~2..@~1", "feat: 1")]
    public void HeadHasAShortName(string range, string expected)
    {
        _shop.CommitShop();
        Git.Checkout("feat/a", isNew: true);
        _shop.Change("feat: 1", "a.txt");
        _shop.Change("feat: 2", "a.txt");
        Git.Repository.Refs.UpdateTarget("refs/heads/main", Git.Head.Parents.Single().Sha);

        var history = _shop.Replay(new HistoryRequest { Range = range, Kind = TriggerKind.PullRequest });

        history.Steps.Single().HeadCommit.Subject.ShouldBe(expected);
        history.Context.Source.ShouldBe(range.EndsWith('1') ? null : "feat/a");
    }

    [Fact]
    public void ATagComesBeforeABranchWithItsName()
    {
        _shop.CommitShop();
        _shop.Git.Repository.Tags.Add("x", _shop.Change("feat: tag", "a.txt"));
        Git.Checkout("x", isNew: true);
        _shop.Change("feat: branch", "a.txt");

        var tag = _shop.Replay(new HistoryRequest { Range = "main~1..x", Kind = TriggerKind.PullRequest });
        var branch = _shop.Replay(new HistoryRequest { Range = "main~1..heads/x", Kind = TriggerKind.PullRequest });

        tag.Steps.Single().HeadCommit.Subject.ShouldBe("feat: tag");
        tag.Context.Source.ShouldBeNull();
        tag.Notes[0].ShouldBe("'x' is a tag and a branch, and the tag counts, as in git. The branch is 'heads/x'.");
        branch.Steps.Count.ShouldBe(2);
        branch.Context.Source.ShouldBe("x");
        branch.Notes.ShouldBeEmpty();
    }

    [Fact]
    public void ASubmoduleInAWorktreeOfAShallowCloneIsNotShallow()
    {
        var first = _shop.CommitShop();
        File.WriteAllText(Path.Combine(Git.Path, ".git", "shallow"), first.Sha + "\n");

        // Where git keeps such a submodule.
        var path = Path.Combine(Git.Path, ".git", "worktrees", "topic", "modules", "lib");
        Repository.Init(path, isBare: true);
        using var submodule = new Repository(path);
        var signature = new Signature("Test", "test@example.com", DateTimeOffset.UnixEpoch);
        var commit = submodule.ObjectDatabase.CreateCommit(signature, signature, "feat: lib", submodule.ObjectDatabase.CreateTree(new TreeDefinition()), [], false);
        submodule.Refs.Add("refs/heads/lib", commit.Id);

        HistorySelection.Create(submodule, new HistoryRequest { Range = "lib..lib" }).Steps.ShouldBeEmpty();
    }

    [Fact]
    public void AShallowCloneIsRefused()
    {
        var first = _shop.CommitShop();
        File.WriteAllText(Path.Combine(Git.Path, ".git", "shallow"), first.Sha + "\n");

        Should.Throw<TriggerException>(() => _shop.Replay()).Message.ShouldContain("git fetch --unshallow");
    }

    [Fact]
    public void AWorktreeOfAShallowCloneIsRefused()
    {
        var first = _shop.CommitShop();
        var path = Path.Combine(Path.GetDirectoryName(Git.Path)!, "worktree");
        Git.Repository.Worktrees.Add("topic", path, isLocked: false);
        using var worktree = new Repository(path);

        HistorySelection.Create(worktree, new HistoryRequest()).Steps.ShouldBeEmpty();
        File.WriteAllText(Path.Combine(Git.Path, ".git", "shallow"), first.Sha + "\n");

        Should.Throw<TriggerException>(() => HistorySelection.Create(worktree, new HistoryRequest())).Message.ShouldContain("git fetch --unshallow");
    }

    private static string GetSubjects(TriggerHistory history)
    {
        return string.Join(' ', history.Steps.Select(step => step.HeadCommit.Subject));
    }
}
