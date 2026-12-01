using System.Text.Json;

namespace _42.Platform.Exhibition.Apps.Shared;

// The Solution of the application, as its annotation says it. The values are the annotation's, as JSON.
public sealed record SolutionInfo(string Key, string? Title, string? Description, JsonElement Values);
