using System;
using System.Collections.Generic;

namespace _42.Platform.Exhibition.Apps.Shared.UnitTests.Support;

// One step: a write and what the applications must show after it. A step with the outcome Refused is a write that
// the platform refuses with a schema, so nothing changes and it has no restore.
internal sealed record ScenarioStep(string Id, string Outcome, ScenarioWrite Write, IReadOnlyList<ScenarioEffect> Effects)
{
    public bool IsAccepted => string.Equals(Outcome, "Accepted", StringComparison.Ordinal);
}
