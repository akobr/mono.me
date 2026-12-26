using _42.Monorepo.Cli.Triggers.Planning;

namespace _42.Monorepo.Cli.Triggers;

/// <summary>
/// Creates the plan of the checked-out commit.
/// </summary>
public interface ITriggerPlanService
{
    /// <param name="source">Where the range of commits comes from.</param>
    /// <param name="baseRevision">The revision to compare with in a local run; null for the default branch.</param>
    /// <exception cref="TriggerException">The range or the configuration is not valid.</exception>
    TriggerPlan CreatePlan(TriggerContextSource source, string? baseRevision);

    /// <summary>
    /// Checks that a plan belongs to the checked-out commit.
    /// </summary>
    /// <exception cref="TriggerException">The plan is of another commit.</exception>
    void EnsureCurrent(TriggerPlan plan);
}
