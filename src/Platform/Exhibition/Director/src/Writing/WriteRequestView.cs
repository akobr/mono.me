using System.Text.Json;

namespace _42.Platform.Exhibition.Director.Writing;

// A call of the platform as the SPA shows it: the method, the path below the API's base, the content type and the
// body. Never a header: the Authorization of the machine is not part of what a visitor sees.
public sealed record WriteRequestView(string Method, string Path, string? ContentType, JsonElement? Body);
