namespace _42.Platform.Exhibition.Apps.Hr;

// hr.relocation of HammockHR: what a freshly acquired engineer gets, and how many of them a quarter should bring.
public sealed record RelocationSettings(string? Package, IReadOnlyList<string> Includes, int? QuarterlyTarget);
