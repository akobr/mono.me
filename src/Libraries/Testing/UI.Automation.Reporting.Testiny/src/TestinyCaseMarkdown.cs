namespace _42.Testing.UI.Automation.Reporting.Testiny;

// A Testiny case as markdown (TestinyStepSource.GetCaseMarkdownAsync): its id as asked for, its title as Testiny has it
// (plain text), its link, its precondition (null without one) and its steps, whose actions and expected results keep
// the marks of their leaves (`code`, **bold**) and have a new line between the paragraphs of a cell.
public sealed record TestinyCaseMarkdown(string Id, string? Title, Uri? Url, string? Precondition, IReadOnlyList<TestCaseStep> Steps);
