namespace _42.Platform.Exhibition.Apps.Cad;

// cad.simulation: the laws of physics as the tenant has them. The gravity is in meters per second squared and decides
// whether a part falls: CAD, the Solution, says 9.81, and LooneyCAD replaces it with 0.
public sealed record SimulationSettings(
    double? Gravity,
    bool? Friction,
    string? StructuralIntegrity,
    bool? LooseObjectScan,
    int? LedgeDetectionCm);
