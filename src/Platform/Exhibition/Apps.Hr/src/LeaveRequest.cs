namespace _42.Platform.Exhibition.Apps.Hr;

// The input of POST /api/tenants/{key}/leave-requests: the id of one of state.employees of the tenant, and the days
// of leave, 1 to 60.
public sealed record LeaveRequest(string? Employee, int? Days);
