using System;
using System.Linq;
using _42.Monorepo.Cli.Triggers.Configuration;
using _42.Monorepo.Cli.Triggers.Snapshots;

namespace _42.Monorepo.Cli.Triggers.Dependencies;

/// <summary>
/// Reads <c>items[].dependencies</c>: items, and files that no project file mentions.
/// </summary>
public sealed class ManualDependencyProvider : IDependencyProvider
{
    public void AddDependencies(DependencySource source, DependencyGraph graph)
    {
        foreach (var item in source.Configuration.Items.Values)
        {
            foreach (var dependency in item.Dependencies)
            {
                AddDependency(item, dependency, source, graph);
            }
        }
    }

    private static void AddDependency(ItemConfiguration item, string dependency, DependencySource source, DependencyGraph graph)
    {
        var path = RepositoryPath.Normalize(dependency);

        if (source.Items.Find(path) is not null)
        {
            if (RepositoryPath.IsAtOrBelow(item.Path, path))
            {
                graph.AddError($"{item.JsonPath}.dependencies: '{dependency}' contains the item itself");
                return;
            }

            graph.AddItemReference(item.Path, path);
            return;
        }

        if (source.Snapshot.HasFile(path))
        {
            graph.AddInput(item.Path, path);
            return;
        }

        if (source.Snapshot.HasFolder(path))
        {
            graph.AddInput(item.Path, GlobPattern.Create(path + "/**"));
            return;
        }

        if (GlobPattern.HasWildcard(path))
        {
            if (!GlobPattern.TryParse(path, out var pattern, out var error))
            {
                graph.AddError($"{item.JsonPath}.dependencies: {error}");
                return;
            }

            if (source.Snapshot.Files.Any(pattern.IsMatch))
            {
                graph.AddInput(item.Path, pattern);
                return;
            }
        }

        // A dependency that matches nothing would be a build that silently never runs.
        graph.AddError($"{item.JsonPath}.dependencies: '{dependency}' is no item and no file of the repository{Suggest(path, source.Snapshot)}");
    }

    private static string Suggest(string path, ICommitSnapshot snapshot)
    {
        var match = snapshot.Files
            .Select(file => file.Length > path.Length && file[path.Length] == '/' ? file[..path.Length] : file)
            .FirstOrDefault(candidate => candidate.Equals(path, StringComparison.OrdinalIgnoreCase));

        return match is null ? string.Empty : $"; did you mean '{match}'?";
    }
}
