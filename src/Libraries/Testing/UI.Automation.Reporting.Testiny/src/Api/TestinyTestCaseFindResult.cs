using System.Text.Json.Serialization;

namespace _42.Testing.UI.Automation.Reporting.Testiny.Api;

// The answer of POST /testcase/find with the cases' values.
internal sealed record TestinyTestCaseFindResult
{
    [JsonPropertyName("data")]
    public List<TestinyTestCase> Data { get; init; } = [];
}
