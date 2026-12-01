using System.Text.Json;

namespace _42.Platform.Exhibition.Apps.Shared.UnitTests.Support;

// A write of a scenario or of the baseline: ConfigurationPatch (a JSON Patch), AnnotationPatch (a merge patch) or
// KeyValueSet ({ "Value", "ContentType" }), with the body to apply and the body that puts it back.
internal sealed record ScenarioWrite(string Kind, string Key, JsonElement Apply, JsonElement? Restore);
