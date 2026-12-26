using System.Collections.Generic;

namespace _42.Monorepo.Cli.Triggers.Snapshots;

/// <summary>
/// The files of one commit. A plan reads nothing else, so the same commit always gives the same plan.
/// </summary>
public interface ICommitSnapshot
{
    /// <summary>
    /// Gets the paths of all files in ordinal order.
    /// </summary>
    IReadOnlyList<string> Files { get; }

    bool HasFile(string path);

    bool HasFolder(string path);

    /// <summary>
    /// Reads a text file.
    /// </summary>
    /// <returns>The text; null when the file does not exist.</returns>
    string? ReadText(string path);
}
