namespace _42.Testing.UI.Automation;

// A case of a test case management system as a recording shows it: its own id (the case's, also when a link named it by
// an alias), its title and the link of its page in the system, each null when the system does not give it, and its
// steps. Preconditions: the text of the case's description that comes before its steps, such as the ## Preconditions of
// a case file; null when the system gives none. The QA review gives it to the reviewer.
public sealed record TestCaseDetails(string Id, string? Title, Uri? Url, IReadOnlyList<TestCaseStep> Steps, string? Preconditions = null);
