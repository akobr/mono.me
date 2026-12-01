namespace _42.Platform.Exhibition.Apps.Hr;

// hr.reconstitution of ToonDayHR: how an employee is put back together after an incident, and how often a day.
public sealed record ReconstitutionSettings(IReadOnlyList<string> Methods, int? MaxPerDay, string? RequiresForm);
