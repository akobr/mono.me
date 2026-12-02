namespace _42.Testing.UI.Automation.Runtime.Recording;

// A step the test started (TestScope.StepAsync), in order from 1: its number in the linked case (CaseStep), its title,
// and the case step's expected result when the recording looked it up.
public sealed record RecordedStep(int Index, int? CaseStep, string Title, string? Expected)
{
    // The name of its tracing group, its chapter card and caption: "Step 2 · Click Bulk create".
    public string Label => $"Step {CaseStep ?? Index} · {Title}";
}
