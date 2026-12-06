namespace _42.Platform.UI.Admin.AutomationTests.Checks;

// An option Playwright refuses (RegexOptionsCheck), at its line of the file: File is the path from the repository,
// Option the name in RegexOptions, Written how the source sets it ("RegexOptions.CultureInvariant", "the inline group
// (?n)").
public sealed record RefusedRegexOption(string File, int Line, string Option, string Written);
