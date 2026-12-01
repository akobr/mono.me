namespace _42.Platform.Exhibition.Apps.Cad;

// The input of POST /api/tenants/{key}/simulations: one of catalogParts of the tenant's settings.
public sealed record SimulationRequest(string? Part);
