namespace _42.Testing.UI.Automation;

// A step of the recorded test: the number of the case step it narrates (null when it names none), its title, its outcome
// (Passed, Failed) and its events in order.
public sealed record ReviewedStep(int? CaseStep, string Title, string Outcome, IReadOnlyList<ReviewedEvent> Events);
