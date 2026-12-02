using System.Text.Json;

namespace _42.Testing.UI.Automation.Runtime.Recording;

// One protocol call of a Playwright trace: its before event (callId, parentId, class, method, title, params, startTime)
// and, when it finished, its after event (endTime, error). Times are the trace's monotonic milliseconds.
public sealed record TraceCall(
    string CallId,
    string? ParentId,
    string Class,
    string Method,
    string? Title,
    JsonElement Params,
    double StartTime,
    double? EndTime,
    string? Error)
{
    public bool Failed => Error is not null;

    // A string parameter, e.g. "selector", "value", "url"; null when missing or not a string.
    public string? Param(string name)
    {
        return Params.ValueKind == JsonValueKind.Object && Params.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
    }
}
