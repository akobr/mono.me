using _42.Monorepo.Cli.Triggers.Snapshots;

namespace _42.Monorepo.Cli.Triggers.Dependencies;

internal static class DependencyGraphExtensions
{
    /// <summary>
    /// Adds what a project file or a package reads by its path: a file, or a folder with everything in it.
    /// </summary>
    public static void AddInputPath(this DependencyGraph graph, string user, string path, ICommitSnapshot snapshot)
    {
        if (snapshot.FindIgnoringCase(path) is { } knownPath)
        {
            graph.AddInput(user, knownPath);

            if (snapshot.HasFolder(knownPath))
            {
                graph.AddInput(user, GlobPattern.Create($"{knownPath}/**"));
            }

            return;
        }

        // The file or the folder can be the one that was deleted, and only the changed files know its real case.
        graph.AddInput(user, GlobPattern.CreateForMsBuild(path));
        graph.AddInput(user, GlobPattern.CreateForMsBuild($"{path}/**"));
        graph.AddMissingFolders(user, RepositoryPath.GetFolder(path), snapshot);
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

        graph.AddMissingFolders(user, folder, snapshot);
    }

    // The files of a submodule are not in the commit, only the submodule itself as one file. So a folder that is no folder of the
    // commit can be a submodule: one that is a file there, or one that was removed. Another folder is never a changed file, so
    // it does no harm here.
    private static void AddMissingFolders(this DependencyGraph graph, string user, string folder, ICommitSnapshot snapshot)
    {
        for (; folder.Length > 0; folder = RepositoryPath.GetFolder(folder))
        {
            var knownPath = snapshot.FindIgnoringCase(folder);

            if (knownPath is null)
            {
                graph.AddInput(user, GlobPattern.CreateForMsBuild(folder));
                continue;
            }

            if (snapshot.HasFile(knownPath))
            {
                graph.AddInput(user, knownPath);
            }

            return;
        }
    }
}
