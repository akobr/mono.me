using System.Text.Json.Serialization;

namespace _42.Testing.UI.Automation.Reporting.Testiny.Api;

// The answer of POST /blob/find.
internal sealed record TestinyBlobFindResult
{
    [JsonPropertyName("data")]
    public List<TestinyBlob> Data { get; init; } = [];
}
