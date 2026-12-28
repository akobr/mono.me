using LibGit2Sharp;

namespace _42.Monorepo.Cli.Triggers.Snapshots;

/// <summary>
/// A file or folder in a folder of a commit.
/// </summary>
/// <param name="Name">The name without the folder.</param>
/// <param name="Type">The type; a submodule is a link to a commit.</param>
/// <param name="Id">The id of the content.</param>
public sealed record GitEntry(string Name, TreeEntryTargetType Type, ObjectId Id);
