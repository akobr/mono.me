using LibGit2Sharp;

namespace _42.Monorepo.Cli.Triggers.Ranges;

/// <summary>
/// Knows where the range of commits comes from: one implementation per CI system, and one for a local run.
/// </summary>
public interface ITriggerContextProvider
{
    /// <summary>
    /// Gets the context of the checked-out commit.
    /// </summary>
    /// <param name="repository">The repository.</param>
    /// <param name="baseRevision">The revision to compare with instead of the default one; null for the default.</param>
    /// <exception cref="TriggerException">The range cannot be determined.</exception>
    TriggerContext GetContext(IRepository repository, string? baseRevision);
}
