namespace _42.Platform.Exhibition.Apps.Cad;

// What LooneyCAD makes of a tenant's configuration, and of the JobInstance of its gravity worker (Job). A part that
// the documents do not have is null, and absent in the answer. The catalog of parts is always a list, because a
// simulation takes its part from it: without one in the document it is empty, and nothing can be dropped.
public sealed record CadSettings(
    string? Units,
    double? PrecisionMm,
    SimulationSettings? Simulation,
    RenderingSettings? Rendering,
    IReadOnlyList<string>? ExportFormats,
    IReadOnlyList<string> CatalogParts,
    IReadOnlyList<string>? Projects,
    CollaborationSettings? Collaboration,
    PhysicsSettings? Physics,
    InventorySettings? Inventory,
    SafetySettings? Safety,
    JobSettings? Job);
