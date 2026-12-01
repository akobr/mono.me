using System.Text.Json;

namespace _42.Platform.Exhibition.Director.Catalog;

// One write of a step with both values: what to apply and what to restore. So the Director never has to remember
// what was there. A Refused step has no restore.
public sealed record ScenarioWrite(WriteKind Kind, string Key, JsonElement Apply, JsonElement? Restore);
