using System.IO;
using System.Text;
using LibGit2Sharp;

namespace _42.Monorepo.Cli.Commands.Release.Unattended;

/// <summary>
/// Creates a commit only in the database of git. No branch, no file and nothing in the staging area changes, so there is
/// nothing to take back when it is not used.
/// </summary>
internal sealed class ReleaseCommitBuilder(IRepository repository)
{
    private readonly Commit _parent = repository.Head.Tip;
    private readonly TreeDefinition _tree = TreeDefinition.From(repository.Head.Tip);

    /// <summary>
    /// Adds a file, or replaces its content.
    /// </summary>
    /// <param name="path">The path in the repository.</param>
    /// <param name="content">The content as it would be in the working tree.</param>
    public void SetFile(string path, byte[] content)
    {
        using var stream = new MemoryStream(content);

        // With the path, git changes the ends of the lines as 'git add' does.
        var blob = repository.ObjectDatabase.CreateBlob(stream, path);
        _tree.Add(path, blob, _parent[path]?.Mode ?? Mode.NonExecutableFile);
    }

    public void SetFile(string path, string content)
    {
        SetFile(path, Encoding.UTF8.GetBytes(content));
    }

    public Commit Create(string message, Signature author, Signature committer)
    {
        var tree = repository.ObjectDatabase.CreateTree(_tree);
        return repository.ObjectDatabase.CreateCommit(author, committer, message, tree, [_parent], prettifyMessage: true);
    }
}
