using _42.Monorepo.Cli.Triggers.Snapshots;

namespace _42.Monorepo.Cli.UnitTests.Triggers.Testing;

/// <summary>
/// The files of a commit, without git.
/// </summary>
internal sealed class MemorySnapshot(IReadOnlyDictionary<string, string> files) : CommitSnapshot(files.Keys)
{
    public MemorySnapshot(params string[] files)
        : this(files.ToDictionary(file => file, _ => string.Empty))
    {
        // no operation
    }

    public override string? ReadText(string path)
    {
        return files.GetValueOrDefault(path);
    }
}
