using System.Text.Json;

using Newtonsoft.Json.Linq;

namespace _42.Platform.Exhibition.Apps.Shared;

// One good read of a resolved configuration. Nothing changes it after the read, so every request shares it.
internal sealed class ConfigurationSnapshot
{
    private readonly Lazy<JsonElement> _json;

    public ConfigurationSnapshot(string key, long version, string? etag, DateTimeOffset readAt, JObject content)
    {
        Key = key;
        Version = version;
        Etag = etag;
        ReadAt = readAt;
        Content = content;
        _json = new Lazy<JsonElement>(ToJson);
    }

    public string Key { get; }

    // The version of the annotation's own document. It does not move when an ancestor, an annotation or a pair does.
    public long Version { get; }

    // The tag of the platform's answer, which marks what was read.
    public string? Etag { get; }

    public DateTimeOffset ReadAt { get; }

    // The resolved document as the library gave it. Read it, never change it.
    public JObject Content { get; }

    // The same document for an answer of the service, with every number as it was written.
    public JsonElement Json => _json.Value;

    private JsonElement ToJson()
    {
        using var document = JsonDocument.Parse(Content.ToString(Newtonsoft.Json.Formatting.None));
        return document.RootElement.Clone();
    }
}
