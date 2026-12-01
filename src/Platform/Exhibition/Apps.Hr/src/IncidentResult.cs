namespace _42.Platform.Exhibition.Apps.Hr;

// An incident: the employee lost a life and was put back together. The lives left are what the tenant's configuration
// gives minus the lost ones. With an alert, the channel that hears of it. The method, the form and the channel are
// absent where the tenant's configuration has none.
public sealed record IncidentResult(
    string Employee,
    string Name,
    int LivesLost,
    int LivesLeft,
    bool Alert,
    string? AlertChannel,
    string? Method,
    string? Form,
    string Message);
