using _42.Monorepo.Cli.Triggers.Configuration;
using _42.Monorepo.Cli.Triggers.Snapshots;

namespace _42.Monorepo.Cli.Triggers.Dependencies;

/// <summary>
/// What a provider reads.
/// </summary>
public sealed record DependencySource(ICommitSnapshot Snapshot, TriggersConfiguration Configuration, RepositoryItems Items);
