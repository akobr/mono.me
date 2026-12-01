namespace _42.Platform.Exhibition.Apps.Hr;

// hr.leave: the base days of the Solution, the bonus days of the Application or the AppUsage, and their total. The
// total is a math binding of the platform, which answers a decimal (27.0): here it is the whole number it stands for.
public sealed record LeaveSettings(int? BaseDays, int? BonusDays, int? TotalDays, bool? CarryOver);
