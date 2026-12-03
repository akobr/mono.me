using System.Text.Json;
using System.Text.Json.Serialization;

namespace _42.Testing.UI.Automation.Reporting.Testiny.Api;

// A test case as POST /testcase/find answers it with omitLargeValues false: the template (STEPS: a table of steps in
// content_text; TEXT: steps_text and expected_result_text) and the rich texts, each a Slate document as a JSON string.
internal sealed record TestinyTestCase
{
    [JsonPropertyName("id")]
    public long Id { get; init; }

    [JsonPropertyName("title")]
    public string? Title { get; init; }

    [JsonPropertyName("template")]
    public string? Template { get; init; }

    [JsonPropertyName("content_text")]
    public string? ContentText { get; init; }

    [JsonPropertyName("steps_text")]
    public string? StepsText { get; init; }

    [JsonPropertyName("expected_result_text")]
    public string? ExpectedResultText { get; init; }

    // The case's folder with the map testcase and testcase_folder: { "testcase_id": 181, "testcase_folder_id": 62 }
    // (an array is read by its first item).
    [JsonPropertyName("testcase_folder_testcase_values")]
    public JsonElement? FolderMapping { get; init; }

    // The folder of the case, when the request mapped it.
    public long? FolderId()
    {
        if (FolderMapping is not { } mapping)
        {
            return null;
        }

        var values = mapping.ValueKind == JsonValueKind.Array && mapping.GetArrayLength() > 0 ? mapping[0] : mapping;
        return values.ValueKind == JsonValueKind.Object
            && values.TryGetProperty("testcase_folder_id", out var folder)
            && folder.TryGetInt64(out var id)
            ? id
            : null;
    }
}
