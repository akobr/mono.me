using System;
using System.Collections.Generic;
using System.Linq;

namespace _42.Monorepo.Cli.Triggers.Snapshots;

/// <summary>
/// The part of a snapshot that needs only the list of files.
/// </summary>
public abstract class CommitSnapshot : ICommitSnapshot
{
    private readonly HashSet<string> _files;
    private readonly HashSet<string> _folders;
    private readonly Lazy<Dictionary<string, string>> _pathsIgnoringCase;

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

        _pathsIgnoringCase = new Lazy<Dictionary<string, string>>(CreatePathsIgnoringCase);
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

    public string? FindIgnoringCase(string path)
    {
        return HasFile(path) || HasFolder(path)
            ? path
            : _pathsIgnoringCase.Value.GetValueOrDefault(path);
    }

    public abstract T? Read<T>(string path, Func<string, T> parse)
        where T : class;

    private Dictionary<string, string> CreatePathsIgnoringCase()
    {
        var paths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var path in _files.Concat(_folders).Order(StringComparer.Ordinal))
        {
            paths.TryAdd(path, path);
        }

        return paths;
    }
}
