using System.Text.Json.Serialization;

namespace _42.Platform.Exhibition.Apps.Cad;

// How a simulation is drawn, from cad.rendering of the tenant: the SPA draws its scene by it. The style is absent
// for a tenant without one, also in the visitor's state, which writes a null otherwise.
public sealed record Drawing(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Style,
    bool Outlines,
    bool SpeedLines);
