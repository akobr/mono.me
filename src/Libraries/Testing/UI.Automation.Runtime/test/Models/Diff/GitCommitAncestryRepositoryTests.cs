using System.Diagnostics;
using System.IO.Abstractions;
using _42.Testing.UI.Automation.Runtime.Models.Diff;

namespace _42.Testing.UI.Automation.Runtime.UnitTests.Models.Diff;

// The ancestry of a merged pull request's commit in real repositories, below a temporary folder: a pull request is merged
// by rebase, which gives its commit another id on main, and its branch is deleted, so only refs/pull/<n>/head of the
// remote still has the commit that a recording names. A clone does not fetch that ref: git does not know the commit until
// the tools of the recordings fetch it (Record-Tests.ps1 and Platform.Cli.AutomationTests.yml), with the refspec below.
public sealed class GitCommitAncestryRepositoryTests : IDisposable
{
    // A namespace outside refs/remotes, so `git branch -r`, which tells whether a commit was pushed, does not list it.
    private const string PullRequests = "+refs/pull/*/head:refs/output-diff/pull/*";

    private readonly IFileSystem files = new FileSystem();
    private readonly string root;

    // The clock of the machine that commits, when it is wrong.
    private DateTimeOffset? date;

    public GitCommitAncestryRepositoryTests()
    {
        root = files.Directory.CreateTempSubdirectory("commit-ancestry-").FullName;
    }

    public void Dispose()
    {
        // git writes its objects read-only, which Windows does not delete.
        foreach (var file in files.Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            files.File.SetAttributes(file, FileAttributes.Normal);
        }

        files.Directory.Delete(root, recursive: true);
    }

    [Fact]
    public void Of_KnowsTheCommitOfAMergedPullRequest_OnceItsRefIsFetched()
    {
        var origin = files.Path.Combine(root, "origin");
        var clone = files.Path.Combine(root, "clone");
        files.Directory.CreateDirectory(origin);
        Git(origin, "init", "--quiet", "--initial-branch=main");
        Commit(origin, "start");
        var merged = PullRequest(origin, 1, "merged");
        var open = PullRequest(origin, 2, "open");
        Commit(origin, "other");
        Git(origin, "cherry-pick", merged);
        var main = Git(origin, "rev-parse", "HEAD");

        // As a job's checkout: the branches and their history, without the objects only refs/pull has.
        Git(root, "clone", "--quiet", "--no-local", origin, clone);
        var before = new GitCommitAncestry(clone).Of(merged, main);
        Git(clone, "fetch", "--no-tags", "--quiet", "origin", PullRequests);
        var ancestry = new GitCommitAncestry(clone);

        main.ShouldNotBe(merged);
        before.ShouldBe(CommitAncestry.Unknown);
        ancestry.Of(merged, main).ShouldBe(CommitAncestry.Ancestor);
        ancestry.Of(merged[..7], main).ShouldBe(CommitAncestry.Ancestor);
        ancestry.Of(open, main).ShouldBe(CommitAncestry.NotAncestor);
        Git(clone, "branch", "-r", "--contains", merged).ShouldBeEmpty();
    }

    // git cherry compares the lines around a change too, and another merge changed one of them before this merge.
    [Fact]
    public void Of_KnowsTheCommitOfAMergedPullRequest_WhoseNeighbouringLineChangedBeforeTheMerge()
    {
        Git(root, "init", "--quiet", "--initial-branch=main");
        Write("one\ntwo\nthree\n", "start");
        var start = Git(root, "rev-parse", "HEAD");
        Git(root, "checkout", "--quiet", "-b", "feature");
        Write("one\ntwo\nTHREE\n", "change three");
        var recorded = Git(root, "rev-parse", "HEAD");
        Git(root, "checkout", "--quiet", "main");
        Write("ONE\ntwo\nthree\n", "change one");
        var before = Git(root, "rev-parse", "HEAD");
        Git(root, "cherry-pick", recorded);
        Commit(root, "other");
        var main = Git(root, "rev-parse", "HEAD");
        var ancestry = new GitCommitAncestry(root);

        Git(root, "cherry", main, recorded, start).ShouldStartWith("+");
        ancestry.Of(recorded, main).ShouldBe(CommitAncestry.Ancestor);
        ancestry.Of(recorded[..7], main).ShouldBe(CommitAncestry.Ancestor);
        ancestry.Of(recorded, before).ShouldBe(CommitAncestry.NotAncestor);
    }

    // The clock of the machine that wrote the commit was days ahead of the one that merged it, or behind it.
    [Theory]
    [InlineData(5)]
    [InlineData(-5)]
    public void Of_KnowsTheCommitOfAMergedPullRequest_WhateverTheClockOfItsMachine(int daysAhead)
    {
        Git(root, "init", "--quiet", "--initial-branch=main");
        Write("one\ntwo\nthree\n", "start");
        Git(root, "checkout", "--quiet", "-b", "feature");
        date = DateTimeOffset.UtcNow.AddDays(daysAhead);
        Write("one\ntwo\nTHREE\n", "change three");
        date = null;
        var recorded = Git(root, "rev-parse", "HEAD");
        Git(root, "checkout", "--quiet", "main");
        Write("ONE\ntwo\nthree\n", "change one");
        Git(root, "cherry-pick", recorded);
        var main = Git(root, "rev-parse", "HEAD");

        Git(root, "cherry", main, recorded, $"{recorded}^").ShouldStartWith("+");
        new GitCommitAncestry(root).Of(recorded, main).ShouldBe(CommitAncestry.Ancestor);
    }

    // git shows a changed binary file without its lines: only the ids of its contents tell two changes of it apart.
    [Theory]
    [InlineData(true, CommitAncestry.NotAncestor)]
    [InlineData(false, CommitAncestry.Ancestor)]
    public void Of_ReadsTheContentsOfABinaryFile_ThatWasAmendedBeforeTheMerge(bool amended, CommitAncestry expected)
    {
        Git(root, "init", "--quiet", "--initial-branch=main");
        Write("\0start", "logo", "logo.png");
        Write("one\ntwo\nthree\n", "start");
        Git(root, "checkout", "--quiet", "-b", "feature");
        files.File.WriteAllText(files.Path.Combine(root, "logo.png"), "\0first");
        Write("one\ntwo\nTHREE\n", "change three and the logo");
        var recorded = Git(root, "rev-parse", "HEAD");
        if (amended)
        {
            files.File.WriteAllText(files.Path.Combine(root, "logo.png"), "\0second");
            Git(root, "commit", "--quiet", "--all", "--amend", "--no-edit");
        }

        Git(root, "checkout", "--quiet", "main");
        Write("ONE\ntwo\nthree\n", "change one");
        Git(root, "cherry-pick", "feature");

        new GitCommitAncestry(root).Of(recorded, Git(root, "rev-parse", "HEAD")).ShouldBe(expected);
    }

    // A renamed file: its other lines may change before the merge, and git cherry compares the lines around a change.
    [Fact]
    public void Of_KnowsTheCommitOfAMergedPullRequest_ThatRenamedAFile()
    {
        const string Rest = "four\nfive\nsix\nseven\neight\nnine\n";
        Git(root, "init", "--quiet", "--initial-branch=main");
        Write($"one\ntwo\nthree\n{Rest}", "start");
        Git(root, "checkout", "--quiet", "-b", "feature");
        Git(root, "mv", "text.txt", "renamed.txt");
        Write($"one\ntwo\nTHREE\n{Rest}", "rename and change three", "renamed.txt");
        var recorded = Git(root, "rev-parse", "HEAD");
        Git(root, "checkout", "--quiet", "main");
        Write($"ONE\ntwo\nthree\n{Rest}", "change one");
        Git(root, "cherry-pick", recorded);
        var main = Git(root, "rev-parse", "HEAD");

        Git(root, "cherry", main, recorded, $"{recorded}^").ShouldStartWith("+");
        new GitCommitAncestry(root).Of(recorded, main).ShouldBe(CommitAncestry.Ancestor);
    }

    // A pull request on top of another one: its merge of the other's branch is not in main when only that one is.
    [Fact]
    public void Of_IsNoAncestor_ForTheMergeOfABranchThatIsMergedAlone()
    {
        Git(root, "init", "--quiet", "--initial-branch=main");
        Commit(root, "start");
        Git(root, "checkout", "--quiet", "-b", "below");
        Commit(root, "below");
        var below = Git(root, "rev-parse", "HEAD");
        Git(root, "checkout", "--quiet", "-b", "above", "main");
        Commit(root, "above");
        Git(root, "merge", "--quiet", "--no-edit", "below");
        var recorded = Git(root, "rev-parse", "HEAD");
        Git(root, "checkout", "--quiet", "main");
        Commit(root, "other");
        Git(root, "cherry-pick", below);
        var main = Git(root, "rev-parse", "HEAD");
        var ancestry = new GitCommitAncestry(root);

        Git(root, "cherry", main, recorded, $"{recorded}^").ShouldStartWith("-");
        ancestry.Of(below, main).ShouldBe(CommitAncestry.Ancestor);
        ancestry.Of(recorded, main).ShouldBe(CommitAncestry.NotAncestor);
    }

    // Two commits without a change are one to git cherry.
    [Fact]
    public void Of_IsNoAncestor_ForAnEmptyCommit()
    {
        Git(root, "init", "--quiet", "--initial-branch=main");
        Commit(root, "start");
        Git(root, "checkout", "--quiet", "-b", "feature");
        Git(root, "commit", "--quiet", "--allow-empty", "-m", "trigger the pipeline");
        var recorded = Git(root, "rev-parse", "HEAD");
        Git(root, "checkout", "--quiet", "main");
        Git(root, "commit", "--quiet", "--allow-empty", "-m", "another one");

        Git(root, "cherry", "main", recorded, $"{recorded}^").ShouldStartWith("-");
        new GitCommitAncestry(root).Of(recorded, "main").ShouldBe(CommitAncestry.NotAncestor);
    }

    // A file in another encoding than UTF-8: its two bytes are no character of UTF-8, and still differ.
    [Fact]
    public void Of_IsNoAncestor_WhenTheMergedCommitChangesAByteThatIsNoText()
    {
        Git(root, "init", "--quiet", "--initial-branch=main");
        Write("one\n", "start");
        Git(root, "checkout", "--quiet", "-b", "feature");
        files.File.WriteAllBytes(files.Path.Combine(root, "text.txt"), [.. "caf"u8, 0xE9, (byte)'\n']);
        Git(root, "commit", "--quiet", "--all", "-m", "change one");
        var recorded = Git(root, "rev-parse", "HEAD");
        files.File.WriteAllBytes(files.Path.Combine(root, "text.txt"), [.. "caf"u8, 0xE8, (byte)'\n']);
        Git(root, "commit", "--quiet", "--all", "--amend", "--no-edit");

        new GitCommitAncestry(root).Of(recorded, "feature").ShouldBe(CommitAncestry.NotAncestor);
    }

    // The author, the date and the subject alone are no proof: an amended commit keeps them, with another change.
    [Fact]
    public void Of_IsNoAncestor_WhenTheMergedCommitChangesOtherLines()
    {
        Git(root, "init", "--quiet", "--initial-branch=main");
        Write("one\ntwo\nthree\n", "start");
        Git(root, "checkout", "--quiet", "-b", "feature");
        Write("one\ntwo\nTHREE\n", "change three");
        var recorded = Git(root, "rev-parse", "HEAD");
        files.File.WriteAllText(files.Path.Combine(root, "text.txt"), "one\ntwo\nthird\n");
        Git(root, "commit", "--quiet", "--all", "--amend", "--no-edit");
        var amended = Git(root, "rev-parse", "HEAD");

        amended.ShouldNotBe(recorded);
        new GitCommitAncestry(root).Of(recorded, amended).ShouldBe(CommitAncestry.NotAncestor);
    }

    // A commit that writes the file.
    private void Write(string text, string subject, string name = "text.txt")
    {
        files.File.WriteAllText(files.Path.Combine(root, name), text);
        Git(root, "add", ".");
        Git(root, "commit", "--quiet", "-m", subject);
    }

    // The head of a new pull request: a commit on a branch of main, whose branch is deleted again.
    private string PullRequest(string repository, int number, string name)
    {
        Git(repository, "checkout", "--quiet", "-b", name);
        Commit(repository, name);
        var commit = Git(repository, "rev-parse", "HEAD");
        Git(repository, "update-ref", $"refs/pull/{number}/head", commit);
        Git(repository, "checkout", "--quiet", "main");
        Git(repository, "branch", "--quiet", "-D", name);
        return commit;
    }

    // A commit that adds a file of its own.
    private void Commit(string repository, string name)
    {
        files.File.WriteAllText(files.Path.Combine(repository, $"{name}.txt"), $"{name}\n");
        Git(repository, "add", ".");
        Git(repository, "commit", "--quiet", "-m", name);
    }

    // The output of git in the folder, with an identity of its own and without the settings of the machine and the user
    // (a signature, a hook).
    private string Git(string folder, params string[] arguments)
    {
        var start = new ProcessStartInfo("git") { WorkingDirectory = folder, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        start.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
        start.Environment["GIT_CONFIG_GLOBAL"] = files.Path.Combine(root, "no.gitconfig");
        foreach (var role in new[] { "AUTHOR", "COMMITTER" })
        {
            start.Environment[$"GIT_{role}_NAME"] = "Test";
            start.Environment[$"GIT_{role}_EMAIL"] = "test@example.test";
            if (date is { } wrong)
            {
                start.Environment[$"GIT_{role}_DATE"] = $"@{wrong.ToUnixTimeSeconds()} +0000";
            }
        }

        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start) ?? throw new InvalidOperationException("git did not start.");
        var error = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        process.ExitCode.ShouldBe(0, $"git {string.Join(' ', arguments)}: {error.GetAwaiter().GetResult()}");
        return output.Trim();
    }
}
