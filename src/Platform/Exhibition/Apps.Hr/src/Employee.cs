namespace _42.Platform.Exhibition.Apps.Hr;

// An employee of a tenant's roster. The id, the name and the role are fixed in the code; the lives lost and the days
// of leave taken are the visitor's doing. How many lives are left is no state: it follows the tenant's settings.
public sealed record Employee(string Id, string Name, string Role, int LivesLost, int LeaveDaysTaken);
