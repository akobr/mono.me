using _42.Monorepo.Cli.Model;

namespace _42.Monorepo.Cli.Triggers.Snapshots;

/// <summary>
/// An item of a snapshot.
/// </summary>
/// <param name="Path">The path of its folder, <c>.</c> for the repository.</param>
/// <param name="Kind">The kind of the item.</param>
/// <param name="TypeKey">The key of its type in <c>mrepo.json</c>; null for none.</param>
public sealed record RepositoryItem(string Path, RecordType Kind, string? TypeKey);
