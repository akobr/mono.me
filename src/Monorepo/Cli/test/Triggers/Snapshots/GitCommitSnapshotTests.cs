using _42.Monorepo.Cli.Triggers.Snapshots;
using _42.Monorepo.Cli.UnitTests.Triggers.Testing;
using LibGit2Sharp;
using Shouldly;
using Xunit;

namespace _42.Monorepo.Cli.UnitTests.Triggers.Snapshots;

public sealed class GitCommitSnapshotTests : IDisposable
{
    private readonly GitSandbox _git = new();
    private readonly GitObjectCache _cache;
    private int _parsed;

    public GitCommitSnapshotTests()
    {
        _cache = new GitObjectCache(_git.Repository);
    }

    public void Dispose()
    {
        _git.Dispose();
    }

    [Fact]
    public void FoldersWithTheSameContentKeepTheirPaths()
    {
        // Git has one object for both folders 'images', and one for both files in them.
        _git.Commit("feat: two sites", ("b/images/logo.svg", "logo"), ("a/images/logo.svg", "logo"), ("a-b/x.txt", "x"), ("z.txt", "logo"));

        var snapshot = CreateSnapshot();

        snapshot.Files.ShouldBe(["a-b/x.txt", "a/images/logo.svg", "b/images/logo.svg", "z.txt"]);
        Read(snapshot, "a/images/logo.svg").ShouldBe("logo");
        Read(snapshot, "b/images/logo.svg").ShouldBe("logo");
        _parsed.ShouldBe(1);
    }

    [Fact]
    public void AFileCanMeanSeveralThings()
    {
        _git.Commit("feat: empty", ("mrepo.json", "{}"), ("package.json", "{}"));
        var snapshot = CreateSnapshot();

        snapshot.Read("mrepo.json", text => new Configuration(text)).ShouldBe(new Configuration("{}"));
        snapshot.Read("package.json", text => new Package(text)).ShouldBe(new Package("{}"));
    }

    [Theory]
    [InlineData("none.txt")]
    [InlineData("src/none.txt")]
    [InlineData("none/a.txt")]
    [InlineData("src")]
    [InlineData("src/a.txt/b.txt")]
    [InlineData("SRC/a.txt")]
    [InlineData("module")]
    [InlineData("")]
    public void WhatIsNoFileHasNoText(string path)
    {
        var commit = _git.Commit("feat: a", ("src/a.txt", "a"));
        var tree = TreeDefinition.From(commit).AddGitLink("module", commit.Id);
        var signature = commit.Author;
        var withModule = _git.Repository.ObjectDatabase.CreateCommit(signature, signature, "feat: b", _git.Repository.ObjectDatabase.CreateTree(tree), [commit], false);

        var snapshot = new GitCommitSnapshot(withModule, _cache);

        snapshot.Files.ShouldBe(["module", "src/a.txt"]);
        Read(snapshot, path).ShouldBeNull();
        Read(snapshot, "src/a.txt").ShouldBe("a");
    }

    [Fact]
    public void ACommitReadsOnlyWhatIsNew()
    {
        _git.Commit("feat: 1", ("a.txt", "a"), ("b.txt", "1"));
        ReadAll();
        _parsed.ShouldBe(2);

        _git.Commit("fix: 2", ("b.txt", "2"));
        ReadAll();
        _parsed.ShouldBe(3);

        // The first version of 'b.txt' was in the last commit but one, so it is forgotten; 'a.txt' was always used.
        _git.Commit("revert: 2", ("b.txt", "1"));
        ReadAll();
        _parsed.ShouldBe(4);
        return;

        void ReadAll()
        {
            _cache.StartCommit();
            var snapshot = CreateSnapshot();
            Read(snapshot, "a.txt").ShouldBe("a");
            Read(snapshot, "b.txt").ShouldNotBeNull();
        }
    }

    private GitCommitSnapshot CreateSnapshot()
    {
        return new GitCommitSnapshot(_git.Head, _cache);
    }

    private string? Read(GitCommitSnapshot snapshot, string path)
    {
        return snapshot.Read(path, text =>
        {
            _parsed++;
            return text;
        });
    }

    private sealed record Configuration(string Text);

    private sealed record Package(string Text);
}
