namespace _42.Monorepo.Cli.Triggers.Dependencies;

/// <summary>
/// Finds the dependencies of one kind.
/// </summary>
public interface IDependencyProvider
{
    void AddDependencies(DependencySource source, DependencyGraph graph);
}
