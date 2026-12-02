namespace _42.Platform.Exhibition.Apps.Cad;

// toonSafety of the Company and the Department: how dangerous the place is, and what to wear there.
public sealed record SafetySettings(string? HazardLevel, IReadOnlyList<string>? MandatoryGear);
