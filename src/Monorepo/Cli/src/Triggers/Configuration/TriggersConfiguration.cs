using System;
using System.Collections.Generic;

namespace _42.Monorepo.Cli.Triggers.Configuration;

/// <summary>
/// Everything of <c>mrepo.json</c> that decides a plan.
/// </summary>
public sealed record TriggersConfiguration
{
    /// <summary>
    /// Gets the files whose change affects every item.
    /// </summary>
    public required IReadOnlyList<GlobPattern> Shared { get; init; }

    /// <summary>
    /// Gets the names of files whose change affects every item below their folder.
    /// </summary>
    public required IReadOnlyList<GlobPattern> Inherited { get; init; }

    /// <summary>
    /// Gets the files whose change affects nothing.
    /// </summary>
    public required IReadOnlyList<GlobPattern> Ignored { get; init; }

    public IReadOnlyDictionary<string, EventDefinition> Events { get; init; } = new Dictionary<string, EventDefinition>();

    /// <summary>
    /// Gets the entries of <c>items</c> by their paths.
    /// </summary>
    public IReadOnlyDictionary<string, ItemConfiguration> Items { get; init; } = new Dictionary<string, ItemConfiguration>();

    /// <summary>
    /// Gets the entries of <c>types</c> by their keys.
    /// </summary>
    public IReadOnlyDictionary<string, TypeConfiguration> Types { get; init; } = new Dictionary<string, TypeConfiguration>();

    /// <summary>
    /// Gets the names of the scripts that every item has: of <c>repo.scripts</c>.
    /// </summary>
    public IReadOnlySet<string> RepositoryScripts { get; init; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
}
