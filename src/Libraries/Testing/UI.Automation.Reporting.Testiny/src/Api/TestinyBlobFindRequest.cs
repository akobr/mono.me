using System.Text.Json.Serialization;

namespace _42.Testing.UI.Automation.Reporting.Testiny.Api;

// The body of POST /blob/find (DataReadParams): the blobs of a project whose file name matches a pattern (op "like",
// % as the wildcard), newest first.
internal sealed record TestinyBlobFindRequest
{
    [JsonPropertyName("filter")]
    public required TestinyBlobFilter Filter { get; init; }

    [JsonPropertyName("order")]
    public IReadOnlyList<TestinySortOrder>? Order { get; init; }

    [JsonPropertyName("pagination")]
    public TestinyPagination? Pagination { get; init; }
}
