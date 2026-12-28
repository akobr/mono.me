using System.Collections.Generic;
using _42.Monorepo.Cli.Triggers.Planning;

namespace _42.Monorepo.Cli.Triggers.History;

/// <param name="Planned">The event.</param>
/// <param name="CoveredItems">All items that the event runs for, affected or not.</param>
public sealed record StartedEvent(PlannedEvent Planned, IReadOnlyList<string> CoveredItems);
