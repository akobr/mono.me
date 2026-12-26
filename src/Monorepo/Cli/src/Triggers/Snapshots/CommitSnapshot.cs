using System;
using System.Collections.Generic;

namespace _42.Monorepo.Cli.Triggers.Snapshots;

/// <summary>
/// The part of a snapshot that needs only the list of files.
/// </summary>
public abstract class CommitSnapshot : ICommitSnapshot
{
    private readonly HashSet<string> _files;
    private readonly HashSet<string> _folders;

    protected CommitSnapshot(IEnumerable<string> files)
    {
        _files = new HashSet<string>(files, StringComparer.Ordinal);
        _folders = new HashSet<string>(StringComparer.Ordinal);

        var sorted = new List<string>(_files);
        sorted.Sort(StringComparer.Ordinal);
        Files = sorted;

        foreach (var file in sorted)
        {
            for (var folder = RepositoryPath.GetFolder(file);
                 folder.Length > 0 && _folders.Add(folder);
                 folder = RepositoryPath.GetFolder(folder))
            {
                // the folder is added in the condition
            }
        }
    }

    public IReadOnlyList<string> Files { get; }

    public bool HasFile(string path)
    {
        return _files.Contains(path);
    }

    public bool HasFolder(string path)
    {
        return path == RepositoryPath.ROOT || _folders.Contains(path);
    }

    public abstract string? ReadText(string path);
}
