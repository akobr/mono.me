using System.Collections.Generic;
using System.Text.Json;

namespace _42.Platform.Exhibition.Apps.Shared.UnitTests.Support;

// What one application must show for a step: per tenant, the values at paths of its settings (or "status") before
// and after, and the tenants of the application that stay as they are.
internal sealed record ScenarioEffect(
    string App,
    IReadOnlyList<string> Tenants,
    IReadOnlyDictionary<string, JsonElement> Baseline,
    IReadOnlyDictionary<string, JsonElement> Expect,
    IReadOnlyList<string> Unchanged);
