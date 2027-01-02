using _42.Monorepo.Cli.UnitTests.Testing;
using LibGit2Sharp;
using Shouldly;
using Xunit;
using static _42.Monorepo.Cli.UnitTests.Testing.ScriptedConsole;
using GitCommands = LibGit2Sharp.Commands;

namespace _42.Monorepo.Cli.UnitTests.Commands;

/// <summary>
/// What 'mrepo release' takes into its commit, on a real git repository. The versions are in <see cref="VersionCommandTests"/>.
/// </summary>
[Collection(nameof(MrepoToolCollection))]
public class ReleaseCommandTests
{
    private const string ROOT = ".";
    private const string SHOP = "src/Shop";
    private const string FILE = "src/Shop/file.txt";
    private const string FILE_TEXT = "one\ntwo\nthree\nfour\n";
    private const string NOTES = "docs/release-notes/1.0.1.md";
    private const string STAGED_MESSAGE = "! Other changes are staged, and they would get into the release commit:\n";
    private const string ADVICE = "Nothing has been changed.\nCommit or unstage them, then start the release again.\n";
    private const string MERGE_ADVICE = "Nothing has been changed.\nFinish or abort the merge, then start the release again.\n";

    public enum Staged
    {
        New,
        NewButDeletedAgain,
        Changed,
        Executable,
        Deleted,
        Renamed,
        RenamedAndChanged,
        RenamedInLetterCase,
        TypeChanged,
        VersionFile,
        ReleaseNotes,
        Merge,
        Conflict,
    }

    [Theory]
    [InlineData(Staged.New, "new:          draft.txt")]
    [InlineData(Staged.NewButDeletedAgain, "new:          draft.txt")]
    [InlineData(Staged.Changed, "changed:      src/Shop/file.txt")]
    [InlineData(Staged.Executable, "changed:      src/Shop/file.txt")]
    [InlineData(Staged.Deleted, "deleted:      src/Shop/file.txt")]
    [InlineData(Staged.Renamed, "renamed:      src/Shop/file.txt -> src/Shop/moved.txt")]
    [InlineData(Staged.RenamedAndChanged, "renamed:      src/Shop/file.txt -> src/Shop/moved.txt")]
    [InlineData(Staged.RenamedInLetterCase, "renamed:      src/Shop/file.txt -> src/Shop/File.txt")]
    [InlineData(Staged.TypeChanged, "type changed: src/Shop/file.txt")]
    [InlineData(Staged.VersionFile, "changed:      version.json")]
    [InlineData(Staged.ReleaseNotes, "new:          docs/release-notes/draft.md")]
    [InlineData(Staged.Merge, "new:          src/Shop/change-3.txt", MERGE_ADVICE)]
    [InlineData(Staged.Conflict, "new:          src/Shop/change-4.txt\n    conflict:     src/Shop/file.txt", MERGE_ADVICE)]
    public async Task Release_WithAnotherStagedChange_StopsBeforeItWritesAnything(Staged staged, string expectedLines, string expectedAdvice = ADVICE)
    {
        using var git = CreateReleased();
        Stage(git, staged);
        var before = ReadState(git);
        var console = new ScriptedConsole(ReleaseIt(ENTER));

        (await MrepoTool.RunAsync(git, ROOT, console, "release")).ShouldBe(ExitCodes.WARNING_ABORTED);

        console.Output.ShouldEndWith($"{STAGED_MESSAGE}    {expectedLines}\n{expectedAdvice}", Case.Sensitive);
        ReadState(git).ShouldBe(before);
        git.Exists(NOTES).ShouldBeFalse();
    }

    [Fact]
    public async Task Release_OfAWorkstead_StopsAtAStagedFileOutsideOfIt()
    {
        using var git = CreateReleased();
        git.Write("src/Shop/version.json", """{ "version": "1.0.0", "inherit": true }""");
        git.Commit("fix: b");
        git.Repository.ApplyTag("Shop/v.1.0.0");
        git.Commit("fix: c");
        Stage(git, Staged.New);
        var before = ReadState(git);
        var console = new ScriptedConsole(ReleaseIt(ENTER));

        (await MrepoTool.RunAsync(git, SHOP, console, "release")).ShouldBe(ExitCodes.WARNING_ABORTED);

        console.Output.ShouldContain("new:          draft.txt\n");
        ReadState(git).ShouldBe(before);
    }

    [Theory]
    [InlineData(20, "    new:          draft-20.txt\n")]
    [InlineData(21, "    new:          draft-20.txt\n  ... and 1 more\n")]
    public async Task Release_WithManyStagedFiles_ListsTheFirstOnes(int count, string expectedEnd)
    {
        using var git = CreateReleased();
        foreach (var number in Enumerable.Range(1, count))
        {
            git.Write($"draft-{number:00}.txt", "not finished");
        }

        GitCommands.Stage(git.Repository, "*");
        var console = new ScriptedConsole(ReleaseIt(ENTER));

        (await MrepoTool.RunAsync(git, ROOT, console, "release")).ShouldBe(ExitCodes.WARNING_ABORTED);

        console.Output.ShouldEndWith(expectedEnd + ADVICE);
    }

    [Fact]
    public async Task Release_WithoutTheCommit_LeavesTheStagedFilesStaged()
    {
        using var git = CreateReleased();
        Stage(git, Staged.New);
        var tip = git.Repository.Head.Tip;
        var console = new ScriptedConsole(ReleaseIt("n"));

        (await MrepoTool.RunAsync(git, ROOT, console, "release")).ShouldBe(ExitCodes.SUCCESS);

        console.Output.ShouldNotContain("staged");
        git.Repository.Head.Tip.ShouldBe(tip);
        git.Repository.Head.FriendlyName.ShouldBe("main");
        git.Repository.RetrieveStatus("draft.txt").ShouldBe(FileStatus.NewInIndex);
        git.Repository.RetrieveStatus("version.json").ShouldBe(FileStatus.ModifiedInWorkdir);
        git.Repository.RetrieveStatus(NOTES).ShouldBe(FileStatus.NewInWorkdir);
    }

    [Fact]
    public async Task Release_WithChangesThatAreNotStaged_CommitsOnlyItsOwnFiles()
    {
        using var git = CreateReleased();
        git.Write("src/Shop/version.json", """{ "version": "3.0.0" }""");
        git.Commit("fix: b");
        git.Write(FILE, "changed");
        git.Write("src/Shop/version.json", """{ "version": "4.0.0" }""");
        git.Write("docs/release-notes/draft.md", "not finished");
        File.Delete(Path.Combine(git.Path, "src/Shop/Api/src/Api.csproj"));

        (await MrepoTool.RunAsync(git, ROOT, new ScriptedConsole(ReleaseIt(ENTER)), "release")).ShouldBe(ExitCodes.SUCCESS);

        var commit = git.Repository.Head.Tip;
        commit.Message.ShouldStartWith("release: release of v.1.0.1");
        git.Repository.Diff.Compare<TreeChanges>(commit.Parents.Single().Tree, commit.Tree)
            .Select(change => change.Path)
            .ShouldBe([NOTES, "version.json"], ignoreOrder: true);
        git.Repository.RetrieveStatus(FILE).ShouldBe(FileStatus.ModifiedInWorkdir);
        git.Repository.RetrieveStatus("src/Shop/version.json").ShouldBe(FileStatus.ModifiedInWorkdir);
        git.Repository.RetrieveStatus("docs/release-notes/draft.md").ShouldBe(FileStatus.NewInWorkdir);
        git.Repository.RetrieveStatus("src/Shop/Api/src/Api.csproj").ShouldBe(FileStatus.DeletedFromWorkdir);
    }

    private static GitSandbox CreateReleased()
    {
        var git = new GitSandbox("1.0.0");
        git.Repository.ApplyTag("v.1.0.0");
        git.Write(FILE, FILE_TEXT);
        git.Commit("fix: a");
        return git;
    }

    private static (string Question, string Answer)[] ReleaseIt(string commitAnswer) =>
    [
        ("Please pick what to do next", "release it!"),
        ("Should I automatically prepare a commit", commitAnswer),
    ];

    private static void Stage(GitSandbox git, Staged staged)
    {
        var repository = git.Repository;

        switch (staged)
        {
            case Staged.New:
            case Staged.NewButDeletedAgain:
                git.Write("draft.txt", "not finished");
                GitCommands.Stage(repository, "draft.txt");
                if (staged is Staged.NewButDeletedAgain)
                {
                    File.Delete(Path.Combine(git.Path, "draft.txt"));
                }

                break;

            case Staged.Changed:
                git.Write(FILE, FILE_TEXT + "five\n");
                GitCommands.Stage(repository, FILE);
                break;

            case Staged.Deleted:
                GitCommands.Remove(repository, FILE);
                break;

            case Staged.Renamed:
                GitCommands.Move(repository, FILE, "src/Shop/moved.txt");
                break;

            case Staged.RenamedAndChanged:
                GitCommands.Move(repository, FILE, "src/Shop/moved.txt");
                git.Write("src/Shop/moved.txt", FILE_TEXT + "five\n");
                GitCommands.Stage(repository, "src/Shop/moved.txt");
                break;

            // Only in the staging area: Windows has no such files, or needs more rights for them.
            case Staged.RenamedInLetterCase:
                StageAs(repository, "src/Shop/File.txt", Mode.NonExecutableFile, FILE);
                break;

            case Staged.Executable:
                StageAs(repository, FILE, Mode.ExecutableFile);
                break;

            case Staged.TypeChanged:
                StageAs(repository, FILE, Mode.SymbolicLink);
                break;

            case Staged.VersionFile:
                git.Write("version.json", """{ "version": "1.0.1" }""");
                GitCommands.Stage(repository, "version.json");
                break;

            case Staged.ReleaseNotes:
                git.Write("docs/release-notes/draft.md", "not finished");
                GitCommands.Stage(repository, "docs/release-notes/draft.md");
                break;

            case Staged.Merge:
                GitCommands.Checkout(repository, repository.CreateBranch("other"));
                git.Commit("fix: in the other branch");
                MergeTheOtherBranch(repository).ShouldBe(MergeStatus.NonFastForward);
                break;

            case Staged.Conflict:
                var other = repository.CreateBranch("other");
                git.Write(FILE, "from main");
                git.Commit("fix: in main");
                GitCommands.Checkout(repository, other);
                git.Write(FILE, "from the other branch");
                git.Commit("fix: in the other branch");
                MergeTheOtherBranch(repository).ShouldBe(MergeStatus.Conflicts);
                break;
        }
    }

    private static MergeStatus MergeTheOtherBranch(Repository repository)
    {
        // Independent of 'merge.ff' of the machine.
        var options = new MergeOptions { CommitOnSuccess = false, FastForwardStrategy = FastForwardStrategy.NoFastForward };
        GitCommands.Checkout(repository, "main");
        return repository.Merge("other", repository.Head.Tip.Author, options).Status;
    }

    private static void StageAs(Repository repository, string path, Mode mode, string? oldPath = null)
    {
        var content = repository.Head.Tip[FILE].Target.ShouldBeOfType<Blob>();

        if (oldPath is not null)
        {
            repository.Index.Remove(oldPath);
        }

        repository.Index.Add(content, path, mode);
        repository.Index.Write();
    }

    /// <summary>
    /// Reads everything that a release can change: the commit, the branches, the staging area and the files.
    /// </summary>
    private static string ReadState(GitSandbox git)
    {
        // A new instance, because the tool has used its own one.
        using var repository = new Repository(git.Path);
        var files = Directory.EnumerateFiles(git.Path, "*", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(git.Path, file).Replace('\\', '/'))
            .Where(file => !file.StartsWith(".git/", StringComparison.Ordinal))
            .Select(file => $"{file}: {git.Read(file)}");

        string[] state =
        [
            $"{repository.Head.CanonicalName} {repository.Head.Tip.Sha}",
            .. repository.Refs.Select(reference => $"{reference.CanonicalName} {reference.TargetIdentifier}"),
            .. repository.Index.Select(entry => $"{entry.Path} {entry.Id} {entry.Mode} {entry.StageLevel}"),
            .. files,
        ];

        return string.Join('\n', state);
    }
}
