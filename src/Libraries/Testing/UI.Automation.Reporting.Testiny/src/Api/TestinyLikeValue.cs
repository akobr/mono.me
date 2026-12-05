using System.Text.Json.Serialization;

namespace _42.Testing.UI.Automation.Reporting.Testiny.Api;

// A filter value that matches a pattern: { "op": "like", "value": "case-2-%" }.
internal sealed record TestinyLikeValue([property: JsonPropertyName("value")] string Value)
{
    [JsonPropertyName("op")]
    public string Op => "like";
}
