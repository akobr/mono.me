namespace _42.Testing.UI.Automation;

// One step of a case in a test case management system: its number (1-based, as the case shows it), what to do, and
// what should then be seen; null when the step has no expected result.
public sealed record TestCaseStep(int Number, string Action, string? ExpectedResult);
