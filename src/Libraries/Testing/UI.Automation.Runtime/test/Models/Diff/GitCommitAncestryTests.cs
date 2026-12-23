using _42.Testing.UI.Automation.Runtime.Models.Diff;

namespace _42.Testing.UI.Automation.Runtime.UnitTests.Models.Diff;

// The ancestry of a commit by git's answers: merge-base --is-ancestor, then cherry for a commit copied by a rebase, then
// the author, the date, the subject and the changed lines for a copy that cherry misses.
public sealed class GitCommitAncestryTests
{
    private const string Commit = "3a6b6db";
    private const string Head = "dbcc0f28b";
    private const string Identity = "ada@example.test\t1766500000\tfix: the title";
    private const string Lines = "diff --git a/a b/a\nindex 1..2 100644\n--- a/a\n+++ b/a\n@@ -3 +3 @@ one\n-three\n+THREE\n";

    [Fact]
    public void Of_IsAnAncestor_WhenMergeBaseAnswersZero()
    {
        var git = new FakeGit((0, string.Empty));

        new GitCommitAncestry("repo", git.Run).Of(Commit, Head).ShouldBe(CommitAncestry.Ancestor);

        git.Calls.ShouldBe([$"merge-base --is-ancestor {Commit} {Head}"]);
    }

    [Fact]
    public void Of_AsksCherry_WhenMergeBaseAnswersOne()
    {
        var git = new FakeGit((1, string.Empty), (0, "- 3a6b6db0c1d2e3f4a5b6c7d8e9f0a1b2c3d4e5f6\n"), (0, "3a6b6db0 1111\n"));

        new GitCommitAncestry("repo", git.Run).Of(Commit, Head).ShouldBe(CommitAncestry.Ancestor);

        git.Calls.ShouldBe([$"merge-base --is-ancestor {Commit} {Head}", $"cherry {Head} {Commit} {Commit}^", $"rev-list --parents -1 {Commit} --"]);
    }

    // The lines of git cherry are those of the commits it merged.
    [Fact]
    public void Of_IsNoAncestor_ForAMergeOfCommitsThatHaveCopies()
    {
        var git = new FakeGit((1, string.Empty), (0, "- c5f0f92e\n"), (0, "3a6b6db0 1111 2222\n"));

        new GitCommitAncestry("repo", git.Run).Of(Commit, Head).ShouldBe(CommitAncestry.NotAncestor);
    }

    // The walk of the history ends a day before the commit was written, by the earlier one of its two dates; the numbers of
    // the lines and the ids of the files differ in the copy.
    [Theory]
    [InlineData("+ 3a6b6db0c1d2e3f4a5b6c7d8e9f0a1b2c3d4e5f6\n", 1766500500, 1766413600)]
    [InlineData("", 1766300000, 1766213600)]
    public void Of_LooksForACopyWithTheSameLines_WhenCherryHasNone(string cherry, long committed, long walkEnds)
    {
        var git = new FakeGit(
            (1, string.Empty),
            (0, cherry),
            (0, $"commit 3a6b6db0\n{committed}\t{Identity}\n"),
            (0, $"commit aaa\n1766600000\tada@example.test\t1766500001\tfix: the title\ncommit bbb\n1766600000\t{Identity}\n"),
            (0, Lines),
            (0, Lines.Replace("index 1..2", "index 3..4", StringComparison.Ordinal).Replace("@@ -3 +3 @@ one", "@@ -9 +9 @@ ONE", StringComparison.Ordinal)));

        new GitCommitAncestry("repo", git.Run).Of(Commit, Head).ShouldBe(CommitAncestry.Ancestor);

        git.Calls[2].ShouldBe($"rev-list --format=%ct%x09%ae%x09%at%x09%s -1 {Commit} --");
        git.Calls[3].ShouldBe($"rev-list --format=%ct%x09%ae%x09%at%x09%s --max-age={walkEnds} {Head} --");
        git.Calls[4].ShouldEndWith($"--unified=0 {Commit} --");
        git.Calls[5].ShouldEndWith("--unified=0 bbb --");
        git.Calls.Count.ShouldBe(6);
    }

    [Fact]
    public void Of_IsNoAncestor_WithoutACopy_OrWhenItChangesOtherLines_OrNone()
    {
        (int, string)[] start = [(1, string.Empty), (0, "+ 3a6b6db0\n"), (0, $"commit 3a6b6db0\n1766500000\t{Identity}\n")];
        var other = new FakeGit([.. start, (0, "commit aaa\n1766500000\tbob@example.test\t1766500000\tfix: the title\n")]);
        var changed = new FakeGit([.. start, (0, $"commit bbb\n1766500000\t{Identity}\n"), (0, Lines), (0, Lines.Replace("+THREE", "+third", StringComparison.Ordinal))]);
        var merge = new FakeGit([.. start, (0, $"commit bbb\n1766500000\t{Identity}\n"), (0, string.Empty)]);

        new GitCommitAncestry("repo", other.Run).Of(Commit, Head).ShouldBe(CommitAncestry.NotAncestor);
        new GitCommitAncestry("repo", changed.Run).Of(Commit, Head).ShouldBe(CommitAncestry.NotAncestor);
        new GitCommitAncestry("repo", merge.Run).Of(Commit, Head).ShouldBe(CommitAncestry.NotAncestor);
    }

    [Fact]
    public void Of_IsUnknown_ForAnotherCode_OfEitherStep()
    {
        var unknownCommit = new FakeGit((128, string.Empty));
        var failedCherry = new FakeGit((1, string.Empty), (128, string.Empty));
        var failedCopy = new FakeGit((1, string.Empty), (0, "+ 3a6b6db0\n"), (128, string.Empty));

        new GitCommitAncestry("repo", unknownCommit.Run).Of(Commit, Head).ShouldBe(CommitAncestry.Unknown);
        new GitCommitAncestry("repo", failedCherry.Run).Of(Commit, Head).ShouldBe(CommitAncestry.Unknown);
        new GitCommitAncestry("repo", failedCopy.Run).Of(Commit, Head).ShouldBe(CommitAncestry.Unknown);

        unknownCommit.Calls.Count.ShouldBe(1);
    }

    [Fact]
    public void Of_IsUnknown_WhenGitThrows_OrForAValueThatIsNoCommit()
    {
        var git = new FakeGit();

        new GitCommitAncestry("repo", _ => throw new InvalidOperationException("git did not start.")).Of(Commit, Head).ShouldBe(CommitAncestry.Unknown);
        new GitCommitAncestry("repo", git.Run).Of("--output=x", Head).ShouldBe(CommitAncestry.Unknown);
        new GitCommitAncestry("repo", git.Run).Of(Commit, " ").ShouldBe(CommitAncestry.Unknown);

        git.Calls.ShouldBeEmpty();
    }

    [Fact]
    public void Of_KeepsItsAnswer_ForTheSamePair()
    {
        var git = new FakeGit((0, string.Empty), (1, string.Empty), (0, "- 3a6b6db0\n"), (0, "3a6b6db0 1111\n"));
        var ancestry = new GitCommitAncestry("repo", git.Run);

        ancestry.Of(Commit, Head).ShouldBe(CommitAncestry.Ancestor);
        ancestry.Of(Commit, Head).ShouldBe(CommitAncestry.Ancestor);
        ancestry.Of(Commit, "main").ShouldBe(CommitAncestry.Ancestor);

        git.Calls.Count.ShouldBe(4);
    }

    // git's answers in their order; each call is kept as its arguments joined by spaces.
    private sealed class FakeGit(params (int ExitCode, string Output)[] answers)
    {
        private int next;

        public List<string> Calls { get; } = [];

        public (int ExitCode, string Output) Run(IReadOnlyList<string> arguments)
        {
            Calls.Add(string.Join(' ', arguments));
            return answers[next++];
        }
    }
}
