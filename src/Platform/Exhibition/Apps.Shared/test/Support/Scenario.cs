using System.Collections.Generic;

namespace _42.Platform.Exhibition.Apps.Shared.UnitTests.Support;

// A scenario of the Director's catalog, as far as the applications' tests read it.
internal sealed record Scenario(string Id, IReadOnlyList<ScenarioStep> Steps);
