namespace _42.Platform.Exhibition.Apps.Hr;

// hr.survivalTracking of ToonDayHR: how many lives an employee has, and after how many lost ones the Department's
// channel hears of it.
public sealed record SurvivalSettings(bool? Enabled, int? LivesPerEmployee, string? ResetCycle, int? AlertAfterLosses, string? AlertChannel);
