using System.Threading;
using LibGit2Sharp;

namespace _42.Monorepo.Cli.Triggers.Ranges;

/// <summary>
/// Reads the changed files and the commits of a range.
/// </summary>
public interface IChangeDetector
{
    ChangeSet Detect(IRepository repository, CommitRange range, CancellationToken cancellationToken = default);
}
