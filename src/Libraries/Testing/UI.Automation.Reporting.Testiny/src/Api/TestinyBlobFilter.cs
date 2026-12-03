using System.Text.Json.Serialization;

namespace _42.Testing.UI.Automation.Reporting.Testiny.Api;

internal sealed record TestinyBlobFilter(
    [property: JsonPropertyName("project_id")] long ProjectId,
    [property: JsonPropertyName("filename")] TestinyLikeValue FileName);
