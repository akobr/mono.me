namespace _42.Platform.Exhibition.Apps.Cad;

// cad.rendering: how the tenant's models are drawn. The style, the outlines and the speed lines are also how a
// simulation is drawn.
public sealed record RenderingSettings(
    string? Engine,
    int? MaxSamples,
    bool? Outlines,
    string? Style,
    bool? SpeedLines);
