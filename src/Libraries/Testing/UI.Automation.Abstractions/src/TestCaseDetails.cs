namespace _42.Testing.UI.Automation;

// A case of a test case management system as a recording shows it: its title and the link of its page in the system,
// each null when the system does not give it, and its steps.
public sealed record TestCaseDetails(string Id, string? Title, Uri? Url, IReadOnlyList<TestCaseStep> Steps);
