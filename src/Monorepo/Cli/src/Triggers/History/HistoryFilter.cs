using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

namespace _42.Monorepo.Cli.Triggers.History;

/// <summary>
/// Which steps of a history to show.
/// </summary>
public sealed record HistoryFilter
{
    /// <summary>
    /// Gets the path of an item that has to be affected, or anything below it.
    /// </summary>
    public string? Item { get; init; }

    /// <summary>
    /// Gets the name of an event that has to start.
    /// </summary>
    public string? Event { get; init; }

    [JsonIgnore]
    public bool IsEmpty => Item is null && Event is null;

    /// <summary>
    /// Determines whether a step fits. It never does without a plan, because then nobody knows.
    /// </summary>
    public bool Matches(HistoryStep step)
    {
        if (IsEmpty)
        {
            return true;
        }

        if (step.Plan is null)
        {
            return false;
        }

        // An event of a workstead runs for all of it, so with both, an item counts that is only covered and not affected.
        if (Event is not null)
        {
            return step.Started.Any(started => started.Planned.Event == Event && Contains(started.CoveredItems));
        }

        // An item that only a trailer or a release names is not among the affected ones, but an event starts for it.
        return Contains(step.Plan.Items.Select(item => item.Path))
            || step.Started.Any(started => Contains(started.Planned.Affected));
    }

    public bool Contains(string item)
    {
        return Item is null || RepositoryPath.IsAtOrBelow(item, Item);
    }

    private bool Contains(IEnumerable<string> items)
    {
        return items.Any(Contains);
    }
}
