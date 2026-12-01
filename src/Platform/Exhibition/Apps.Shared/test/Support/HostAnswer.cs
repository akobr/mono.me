using System.Net;
using System.Text.Json;

namespace _42.Platform.Exhibition.Apps.Shared.UnitTests.Support;

// An answer of a service under test: its status, its body as text and as JSON (nothing for a body that is no JSON),
// and its content type.
internal sealed record HostAnswer(HttpStatusCode Status, string Text, JsonElement Json, string? ContentType)
{
    // The code of a problem, or null for an answer that is none.
    public string? Code => Json.ValueKind == JsonValueKind.Object && Json.TryGetProperty("code", out var code) ? code.GetString() : null;

    public bool IsProblem => ContentType == "application/problem+json";
}
