using System.Text.Json.Serialization;

namespace _42.Testing.UI.Automation.Reporting.Testiny.Api;

// GET /project/{id}: the key of a project names it in the links of the web app (https://app.testiny.io/2SP/...).
internal sealed record TestinyProject
{
    [JsonPropertyName("id")]
    public long Id { get; init; }

    [JsonPropertyName("project_key")]
    public string? ProjectKey { get; init; }
}
