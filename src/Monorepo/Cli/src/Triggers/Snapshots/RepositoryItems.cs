using System;
using System.Collections.Generic;
using System.Linq;
using _42.Monorepo.Cli.Configuration;
using _42.Monorepo.Cli.Model;
using _42.Monorepo.Cli.Triggers.Configuration;

namespace _42.Monorepo.Cli.Triggers.Snapshots;

/// <summary>
/// The hierarchy of items of a snapshot, by the rules of <see cref="MonorepoDirectoryFunctions"/> but from the list of files,
/// so it is the same on every machine and knows nothing of folders that git does not track.
/// </summary>
public sealed class RepositoryItems
{
    private readonly SortedDictionary<string, RepositoryItem> _items;

    private RepositoryItems(SortedDictionary<string, RepositoryItem> items)
    {
        _items = items;
        All = _items.Values.ToList();
    }

    /// <summary>
    /// Gets all items in ordinal order of their paths.
    /// </summary>
    public IReadOnlyList<RepositoryItem> All { get; }

    public static RepositoryItems Create(ICommitSnapshot snapshot, TriggersConfiguration configuration)
    {
        var items = new SortedDictionary<string, RepositoryItem>(StringComparer.Ordinal);
        var folders = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var projectFolders = new HashSet<string>(StringComparer.Ordinal);
        var knownFolders = new HashSet<string>(StringComparer.Ordinal);

        foreach (var file in snapshot.Files)
        {
            if (!RepositoryPath.IsAtOrBelow(file, Constants.SOURCE_DIRECTORY_NAME))
            {
                continue;
            }

            if (IsProjectFile(file))
            {
                projectFolders.Add(RepositoryPath.GetFolder(file));
            }

            for (var folder = RepositoryPath.GetFolder(file);
                 folder.Length > Constants.SOURCE_DIRECTORY_NAME.Length && knownFolders.Add(folder);
                 folder = RepositoryPath.GetFolder(folder))
            {
                var parent = RepositoryPath.GetFolder(folder);

                if (!folders.TryGetValue(parent, out var children))
                {
                    folders.Add(parent, children = []);
                }

                children.Add(folder);

                if (RepositoryPath.GetName(folder) == Constants.SOURCE_DIRECTORY_NAME)
                {
                    projectFolders.Add(parent);
                }
            }
        }

        Add(RepositoryPath.ROOT, RecordType.Repository);

        // A folder directly in 'src' is always a workstead, whatever it contains.
        foreach (var folder in GetChildren(Constants.SOURCE_DIRECTORY_NAME))
        {
            Add(folder, RecordType.TopWorkstead);
            AddBelow(folder);
        }

        // Any other folder is an item only when the configuration has an entry for it, also 'src' itself.
        foreach (var (path, _) in configuration.Items)
        {
            if (!items.ContainsKey(path)
                && (path == Constants.SOURCE_DIRECTORY_NAME || !RepositoryPath.IsAtOrBelow(path, Constants.SOURCE_DIRECTORY_NAME))
                && snapshot.HasFolder(path))
            {
                Add(path, RecordType.Special);
            }
        }

        return new RepositoryItems(items);

        void AddBelow(string workstead)
        {
            foreach (var folder in GetChildren(workstead))
            {
                if (projectFolders.Contains(folder))
                {
                    Add(folder, RecordType.Project);
                    continue;
                }

                Add(folder, RecordType.Workstead);
                AddBelow(folder);
            }
        }

        IEnumerable<string> GetChildren(string folder)
        {
            return folders.TryGetValue(folder, out var children)
                ? children.Where(child => !IsExcluded(RepositoryPath.GetName(child)))
                : [];
        }

        void Add(string path, RecordType kind)
        {
            var typeKey = configuration.Items.GetValueOrDefault(path)?.Type ?? GetDefaultTypeKey(kind);
            items.Add(path, new RepositoryItem(path, kind, typeKey));
        }
    }

    /// <summary>
    /// Determines whether a file is a project file such as <c>App.csproj</c>, and not a build script such as
    /// <c>Directory.Build.proj</c>.
    /// </summary>
    public static bool IsProjectFile(string path)
    {
        const string projectSuffix = "proj";
        var extension = path[(path.LastIndexOf('.') + 1)..];
        return extension.Length > projectSuffix.Length
            && extension.Length < path.Length
            && !extension.Contains('/', StringComparison.Ordinal)
            && extension.EndsWith(projectSuffix, StringComparison.OrdinalIgnoreCase);
    }

    public RepositoryItem? Find(string path)
    {
        return _items.GetValueOrDefault(path);
    }

    /// <summary>
    /// Gets the deepest item that contains a path; the path does not have to exist.
    /// </summary>
    public RepositoryItem GetOwner(string path)
    {
        return GetSelfAndAncestors(path).First();
    }

    /// <summary>
    /// Gets the items on the way from a path up to the repository, the nearest first.
    /// </summary>
    public IEnumerable<RepositoryItem> GetSelfAndAncestors(string path)
    {
        for (var current = path; current.Length > 0 && current != RepositoryPath.ROOT; current = RepositoryPath.GetFolder(current))
        {
            if (_items.TryGetValue(current, out var item))
            {
                yield return item;
            }
        }

        yield return _items[RepositoryPath.ROOT];
    }

    public IEnumerable<RepositoryItem> GetAtOrBelow(string folder)
    {
        return All.Where(item => RepositoryPath.IsAtOrBelow(item.Path, folder));
    }

    private static bool IsExcluded(string name)
    {
        // Elsewhere than on Windows, a name can begin with the backslash that is a separator here. The folder before it has no name.
        return name is "" or ['.', ..] or "obj" or "bin";
    }

    // The same as ItemFullOptionsProviderExtensions, which needs a record of an existing folder.
    private static string? GetDefaultTypeKey(RecordType kind)
    {
        return kind switch
        {
            RecordType.Workstead => TypeKeys.DOTNET_WORKSTEAD,
            RecordType.Project => TypeKeys.DOTNET_PROJECT,
            RecordType.Special => TypeKeys.SPECIAL,
            _ => null,
        };
    }
}
