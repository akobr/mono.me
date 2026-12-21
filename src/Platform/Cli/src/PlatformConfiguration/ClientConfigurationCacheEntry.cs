using System;
using System.Text.Json.Serialization;
using _42.Platform.Storyteller.Clients;

namespace _42.Platform.Cli.PlatformConfiguration;

internal sealed record ClientConfigurationCacheEntry
{
    // The API address (general.baseUrl, or STORYTELLER_ENDPOINT of a machine).
    [JsonPropertyName("baseUrl")]
    public string BaseUrl { get; init; } = string.Empty;

    [JsonPropertyName("etag")]
    public string? ETag { get; init; }

    // When the API was asked last, whatever it answered.
    [JsonPropertyName("checkedAt")]
    public DateTimeOffset CheckedAt { get; init; }

    // The last request failed (offline, a timeout, a 5xx); the settings are the ones read before, if any.
    [JsonPropertyName("isFailed")]
    public bool IsFailed { get; init; }

    [JsonPropertyName("settings")]
    public ClientConfiguration Settings { get; init; } = new();

    public bool Matches(string baseUrl)
    {
        return string.Equals(BaseUrl.TrimEnd('/'), baseUrl.TrimEnd('/'), StringComparison.OrdinalIgnoreCase);
    }
}
