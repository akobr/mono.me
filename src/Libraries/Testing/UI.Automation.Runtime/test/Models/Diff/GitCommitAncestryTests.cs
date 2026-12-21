using _42.Testing.UI.Automation.Runtime.Models.Diff;

namespace _42.Testing.UI.Automation.Runtime.UnitTests.Models.Diff;

// The ancestry of a commit by git's answers: merge-base --is-ancestor, then cherry for a commit copied by a rebase.
public sealed class GitCommitAncestryTests
{
    private const string Commit = "3a6b6db";
    private const string Head = "dbcc0f28b";

    [Fact]
    public void Of_IsAnAncestor_WhenMergeBaseAnswersZero()
    {
        var git = new FakeGit((0, string.Empty));

        new GitCommitAncestry("repo", git.Run).Of(Commit, Head).ShouldBe(CommitAncestry.Ancestor);

        git.Calls.ShouldBe([$"merge-base --is-ancestor {Commit} {Head}"]);
    }

    [Theory]
    [InlineData("- 3a6b6db0c1d2e3f4a5b6c7d8e9f0a1b2c3d4e5f6\n", CommitAncestry.Ancestor)]
    [InlineData("+ 3a6b6db0c1d2e3f4a5b6c7d8e9f0a1b2c3d4e5f6\n", CommitAncestry.NotAncestor)]
    [InlineData("", CommitAncestry.NotAncestor)]
    public void Of_AsksCherry_WhenMergeBaseAnswersOne(string cherry, CommitAncestry expected)
    {
        var git = new FakeGit((1, string.Empty), (0, cherry));

        new GitCommitAncestry("repo", git.Run).Of(Commit, Head).ShouldBe(expected);

        git.Calls.ShouldBe([$"merge-base --is-ancestor {Commit} {Head}", $"cherry {Head} {Commit} {Commit}^"]);
    }

    [Fact]
    public void Of_IsUnknown_ForAnotherCode_OfEitherStep()
    {
        var unknownCommit = new FakeGit((128, string.Empty));
        var failedCherry = new FakeGit((1, string.Empty), (128, string.Empty));

        new GitCommitAncestry("repo", unknownCommit.Run).Of(Commit, Head).ShouldBe(CommitAncestry.Unknown);
        new GitCommitAncestry("repo", failedCherry.Run).Of(Commit, Head).ShouldBe(CommitAncestry.Unknown);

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
        var git = new FakeGit((0, string.Empty), (1, string.Empty), (0, string.Empty));
        var ancestry = new GitCommitAncestry("repo", git.Run);

        ancestry.Of(Commit, Head).ShouldBe(CommitAncestry.Ancestor);
        ancestry.Of(Commit, Head).ShouldBe(CommitAncestry.Ancestor);
        ancestry.Of(Commit, "main").ShouldBe(CommitAncestry.NotAncestor);

        git.Calls.Count.ShouldBe(3);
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
