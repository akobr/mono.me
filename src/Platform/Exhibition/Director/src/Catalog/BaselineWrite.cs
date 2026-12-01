using System.Text.Json;

namespace _42.Platform.Exhibition.Director.Catalog;

// A write of the stage's baseline: applied at the start, before the catalog is restored, and never put back.
public sealed record BaselineWrite(WriteKind Kind, string Key, JsonElement Apply, string Explain);
