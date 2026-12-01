using System.Text.Json;

namespace _42.Platform.Exhibition.Apps.Shared;

// GET /api/tenants/{key}/configuration: the resolved document of the tenant as the application read it.
internal sealed record ConfigurationAnswer(string Key, long Version, string? Etag, DateTimeOffset ReadAt, bool Stale, JsonElement Content, DateTimeOffset Now);
