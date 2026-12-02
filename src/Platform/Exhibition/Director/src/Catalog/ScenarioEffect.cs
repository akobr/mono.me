using System.Text.Json;

namespace _42.Platform.Exhibition.Director.Catalog;

// What the applications must show for a step: the values at paths of a tenant's settings before and after. The SPA
// reads the effects; the Director only hands them on.
public sealed record ScenarioEffect(
    string App,
    IReadOnlyList<string> Tenants,
    JsonElement Baseline,
    JsonElement Expect,
    IReadOnlyList<string> Unchanged,
    string Note);
