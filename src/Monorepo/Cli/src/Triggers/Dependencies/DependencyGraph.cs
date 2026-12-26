using System;
using System.Collections.Generic;
using System.Linq;
using _42.Monorepo.Cli.Triggers.Snapshots;

namespace _42.Monorepo.Cli.Triggers.Dependencies;

/// <summary>
/// Who uses what. The nodes are project files and not items: when only the tests of a project use a library, its own users have
/// nothing to do with that library, exactly as in MSBuild. A dependency from <c>mrepo.json</c> is between items.
/// </summary>
public sealed class DependencyGraph(RepositoryItems items)
{
    private readonly Dictionary<string, string> _projects = new(StringComparer.Ordinal);
    private readonly Dictionary<string, SortedSet<string>> _projectUsers = new(StringComparer.Ordinal);
    private readonly Dictionary<string, SortedSet<string>> _itemUsers = new(StringComparer.Ordinal);
    private readonly Dictionary<string, SortedSet<string>> _fileUsers = new(StringComparer.Ordinal);
    private readonly Dictionary<string, SortedSet<string>> _missingFileUsers = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, SortedSet<string>> _missingFolderUsers = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<(string User, GlobPattern Files)> _patternUsers = [];
    private readonly List<string> _notes = [];
    private readonly List<string> _errors = [];
    private ILookup<string, string>? _projectsByItem;

    /// <summary>
    /// Gets what the graph does not know, for the plan.
    /// </summary>
    public IReadOnlyList<string> Notes => _notes;

    /// <summary>
    /// Gets the invalid dependencies of the configuration.
    /// </summary>
    public IReadOnlyList<string> Errors => _errors;

    public static DependencyGraph Create(DependencySource source, IEnumerable<IDependencyProvider> providers)
    {
        var graph = new DependencyGraph(source.Items);

        foreach (var provider in providers)
        {
            provider.AddDependencies(source, graph);
        }

        return graph;
    }

    public void AddProject(string projectFile)
    {
        _projects.TryAdd(projectFile, items.GetOwner(projectFile).Path);
        _projectsByItem = null;
    }

    public void AddProjectReference(string projectFile, string usedProjectFile)
    {
        Add(_projectUsers, usedProjectFile, projectFile);
    }

    public void AddItemReference(string item, string usedItem)
    {
        Add(_itemUsers, usedItem, item);
    }

    /// <summary>
    /// Adds a file that a project (by its project file) or an item (by its path) reads from another place.
    /// </summary>
    public void AddInput(string user, string file)
    {
        Add(_fileUsers, file, user);
    }

    public void AddInput(string user, GlobPattern files)
    {
        _patternUsers.Add((user, files));
    }

    /// <summary>
    /// Adds a file that a user reads, and the commit does not have. Its case makes no difference: only the change that deleted the
    /// file knows the real one.
    /// </summary>
    /// <remarks>
    /// No pattern: a repository can name thousands of such files, for example the ones of restored packages, and every changed
    /// file is matched against every pattern.
    /// </remarks>
    public void AddMissingFile(string user, string file)
    {
        Add(_missingFileUsers, file, user);
    }

    /// <summary>
    /// Adds everything in a folder that a user reads, and the commit does not have. Its case makes no difference.
    /// </summary>
    public void AddMissingFolder(string user, string folder)
    {
        Add(_missingFolderUsers, folder, user);
    }

    public void AddNote(string note)
    {
        _notes.Add(note);
    }

    public void AddError(string error)
    {
        _errors.Add(error);
    }

    public bool IsProject(string node)
    {
        return _projects.ContainsKey(node);
    }

    public string GetItemOfProject(string projectFile)
    {
        return _projects[projectFile];
    }

    /// <summary>
    /// Gets the project files of an item, in ordinal order.
    /// </summary>
    public IEnumerable<string> GetProjects(string item)
    {
        _projectsByItem ??= _projects
            .OrderBy(project => project.Key, StringComparer.Ordinal)
            .ToLookup(project => project.Value, project => project.Key, StringComparer.Ordinal);

        return _projectsByItem[item];
    }

    public IEnumerable<string> GetUsersOfProject(string projectFile)
    {
        return (_projectUsers.GetValueOrDefault(projectFile) ?? []).Where(IsProject);
    }

    /// <summary>
    /// Gets the items that depend on an item by the configuration.
    /// </summary>
    public IEnumerable<string> GetUsersOfItem(string item)
    {
        return _itemUsers.GetValueOrDefault(item) ?? [];
    }

    /// <summary>
    /// Gets the projects and items that read a file from another place, in ordinal order.
    /// </summary>
    public IEnumerable<string> GetUsersOfFile(string file)
    {
        var users = new SortedSet<string>(_fileUsers.GetValueOrDefault(file) ?? [], StringComparer.Ordinal);
        users.UnionWith(_patternUsers.Where(user => user.Files.IsMatch(file)).Select(user => user.User));
        users.UnionWith(_missingFileUsers.GetValueOrDefault(file) ?? []);

        for (var folder = RepositoryPath.GetFolder(file); folder.Length > 0; folder = RepositoryPath.GetFolder(folder))
        {
            users.UnionWith(_missingFolderUsers.GetValueOrDefault(folder) ?? []);
        }

        return users;
    }

    private static void Add(Dictionary<string, SortedSet<string>> map, string key, string value)
    {
        if (!map.TryGetValue(key, out var values))
        {
            map.Add(key, values = new SortedSet<string>(StringComparer.Ordinal));
        }

        values.Add(value);
    }
}
