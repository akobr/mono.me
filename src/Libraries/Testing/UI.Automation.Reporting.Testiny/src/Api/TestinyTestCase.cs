using System.Text.Json.Serialization;

namespace _42.Testing.UI.Automation.Reporting.Testiny.Api;

// A test case as POST /testcase/find answers it with omitLargeValues false: the template (STEPS: a table of steps in
// content_text; TEXT: steps_text and expected_result_text), the precondition and the rich texts, each a Slate document
// as a JSON string.
internal sealed record TestinyTestCase
{
    [JsonPropertyName("id")]
    public long Id { get; init; }

    [JsonPropertyName("title")]
    public string? Title { get; init; }

    [JsonPropertyName("template")]
    public string? Template { get; init; }

    [JsonPropertyName("precondition_text")]
    public string? PreconditionText { get; init; }

    [JsonPropertyName("content_text")]
    public string? ContentText { get; init; }

    [JsonPropertyName("steps_text")]
    public string? StepsText { get; init; }

    [JsonPropertyName("expected_result_text")]
    public string? ExpectedResultText { get; init; }
}
