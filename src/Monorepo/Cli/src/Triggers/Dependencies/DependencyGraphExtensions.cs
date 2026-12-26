using _42.Monorepo.Cli.Triggers.Snapshots;

namespace _42.Monorepo.Cli.Triggers.Dependencies;

internal static class DependencyGraphExtensions
{
    /// <summary>
    /// Adds what a project file or a package reads by its path: a file, or a folder with everything in it.
    /// </summary>
    public static void AddInputPath(this DependencyGraph graph, string user, string path, ICommitSnapshot snapshot)
    {
        // A path that does not exist counts too: the file can be the one that was deleted.
        path = snapshot.FindIgnoringCase(path) ?? path;
        graph.AddInput(user, path);

        if (snapshot.HasFolder(path))
        {
            graph.AddInput(user, GlobPattern.Create($"{path}/**"));
        }

        graph.AddSubmodule(user, RepositoryPath.GetFolder(path), snapshot);
    }

    /// <summary>
    /// Adds the files that a project file names with a pattern.
    /// </summary>
    public static void AddInputPattern(this DependencyGraph graph, string user, string pattern, ICommitSnapshot snapshot)
    {
        graph.AddInput(user, GlobPattern.CreateForMsBuild(pattern));

        var folder = pattern;

        while (GlobPattern.HasWildcard(folder))
        {
            folder = RepositoryPath.GetFolder(folder);
        }

        graph.AddSubmodule(user, folder, snapshot);
    }

    // The files of a submodule are not in the commit, only the submodule itself as one file. So a folder that is a file is one.
    private static void AddSubmodule(this DependencyGraph graph, string user, string folder, ICommitSnapshot snapshot)
    {
        for (; folder.Length > 0; folder = RepositoryPath.GetFolder(folder))
        {
            if (snapshot.FindIgnoringCase(folder) is { } path && snapshot.HasFile(path))
            {
                graph.AddInput(user, path);
                return;
            }
        }
    }
}
