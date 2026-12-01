namespace _42.Platform.Exhibition.Apps.Hr;

// The input of POST /api/tenants/{key}/incidents: the id of one of state.employees of the tenant.
public sealed record IncidentRequest(string? Employee);
