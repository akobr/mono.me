namespace _42.Platform.Exhibition.Apps.Hr;

// hr.payroll. Only HammockHR says how a bonus is delivered.
public sealed record PayrollSettings(string? Cycle, int? Payday, string? Currency, string? BonusDelivery);
