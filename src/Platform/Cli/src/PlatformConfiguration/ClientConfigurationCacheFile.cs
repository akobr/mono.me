using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

namespace _42.Platform.Cli.PlatformConfiguration;

// client-configuration.cache.json in the user directory: what each API answered last. A cache that may be lost.
internal sealed record ClientConfigurationCacheFile
{
    // The APIs asked last are kept; older ones go.
    public const int MaxEntries = 10;

    [JsonPropertyName("entries")]
    public List<ClientConfigurationCacheEntry> Entries { get; init; } = [];

    public ClientConfigurationCacheEntry? Find(string baseUrl)
    {
        return Entries.FirstOrDefault(entry => entry is { Settings: not null } && entry.Matches(baseUrl));
    }

    // The file with the entry in place of the one of its API, first, and at most MaxEntries.
    public ClientConfigurationCacheFile With(ClientConfigurationCacheEntry entry)
    {
        return new ClientConfigurationCacheFile
        {
            Entries = [entry, .. Entries.Where(other => other is not null && !other.Matches(entry.BaseUrl)).Take(MaxEntries - 1)],
        };
    }
}
