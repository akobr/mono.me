using LibGit2Sharp;
using GitCommands = LibGit2Sharp.Commands;

namespace _42.Monorepo.Cli.UnitTests.Triggers.Testing;

/// <summary>
/// A real git repository in a temporary folder.
/// </summary>
internal sealed class GitSandbox : IDisposable
{
    private readonly string _root;
    private DateTimeOffset _time = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

    public GitSandbox()
    {
        _root = Directory.CreateTempSubdirectory("mrepo-tests-").FullName;
        Path = System.IO.Path.Combine(_root, "repository");
        LibGit2Sharp.Repository.Init(Path);
        Repository = new Repository(Path);

        // Independent of 'init.defaultBranch' and 'core.autocrlf' of the machine.
        Repository.Refs.UpdateTarget("HEAD", "refs/heads/main");
        Repository.Config.Set("core.autocrlf", false);
    }

    public string Path { get; }

    public Repository Repository { get; }

    public Commit Head => Repository.Head.Tip;

    /// <summary>
    /// Commits files; a text of null deletes the file.
    /// </summary>
    public Commit Commit(string message, params (string Path, string? Text)[] files)
    {
        foreach (var (path, text) in files)
        {
            var fullPath = System.IO.Path.Combine(Path, path);

            if (text is null)
            {
                File.Delete(fullPath);
                continue;
            }

            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(fullPath)!);
            File.WriteAllText(fullPath, text);
        }

        GitCommands.Stage(Repository, "*");
        var signature = CreateSignature();
        return Repository.Commit(message, signature, signature, new CommitOptions { AllowEmptyCommit = true });
    }

    public void Checkout(string branch, bool isNew = false)
    {
        GitCommands.Checkout(Repository, isNew ? Repository.CreateBranch(branch) : Repository.Branches[branch]);
    }

    /// <summary>
    /// Checks out the merge commit that GitHub creates for a pull request.
    /// </summary>
    public Commit CheckoutPullRequest(string source, string target)
    {
        var merged = Merge(source, target);
        GitCommands.Checkout(Repository, merged);
        return merged;
    }

    /// <summary>
    /// Creates a merge commit without moving a branch.
    /// </summary>
    public Commit Merge(string source, string target)
    {
        var ours = Repository.Branches[target].Tip;
        var theirs = Repository.Branches[source].Tip;
        var tree = Repository.ObjectDatabase.MergeCommits(ours, theirs, new MergeTreeOptions()).Tree;
        var signature = CreateSignature();
        return Repository.ObjectDatabase.CreateCommit(signature, signature, $"Merge {theirs.Sha} into {ours.Sha}", tree, [ours, theirs], prettifyMessage: false);
    }

    public void Dispose()
    {
        Repository.Dispose();

        // Git writes its objects read-only, which Windows does not delete.
        foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(_root, recursive: true);
    }

    private Signature CreateSignature()
    {
        _time = _time.AddMinutes(1);
        return new Signature("Test", "test@example.com", _time);
    }
}
