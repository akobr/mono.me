namespace _42.Platform.Exhibition.Apps.Hr;

// An approved leave request: the days of this request, and where the employee stands against the tenant's total.
public sealed record LeaveResult(
    string Employee,
    string Name,
    int Days,
    int LeaveDaysTaken,
    int LeaveDaysLeft,
    int TotalDays,
    string Message);
