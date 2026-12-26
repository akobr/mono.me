using _42.Monorepo.Cli.Triggers.Configuration;
using _42.Monorepo.Cli.Triggers.Dependencies;
using _42.Monorepo.Cli.Triggers.Snapshots;

namespace _42.Monorepo.Cli.UnitTests.Triggers.Testing;

internal static class Graphs
{
    /// <summary>
    /// Creates a graph with all providers of the tool.
    /// </summary>
    public static DependencyGraph Create(ICommitSnapshot snapshot, TriggersConfiguration configuration, RepositoryItems items)
    {
        return DependencyGraph.Create(
            new DependencySource(snapshot, configuration, items),
            [new MsBuildDependencyProvider(), new NpmDependencyProvider(), new ManualDependencyProvider()]);
    }
}
