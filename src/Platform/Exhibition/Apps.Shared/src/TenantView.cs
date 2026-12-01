using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

using _42.Platform.Storyteller;

namespace _42.Platform.Exhibition.Apps.Shared;

// A tenant as every application answers it. The settings are what the application made of the tenant's
// configuration: absent while the application has no snapshot of it, and then read.error says why. The state is the
// visitor's: startedAt is null until the visitor's first action in the tenant.
internal sealed record TenantView(
    string Key,
    string Company,
    string Application,
    string Department,
    string? Title,
    AnnotationStatus Status,
    IReadOnlyList<string> Labels,
    ReadView Read,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] JsonObject? Settings,
    JsonObject State);
