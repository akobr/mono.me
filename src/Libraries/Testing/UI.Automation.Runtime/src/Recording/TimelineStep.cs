namespace _42.Testing.UI.Automation.Runtime.Recording;

// CaseStep: the number of the step in the linked case, when the test gave it; Expected: that step's expected result.
public sealed record TimelineStep(
    int Index,
    int? CaseStep,
    string Title,
    string? Expected,
    double StartMs,
    double EndMs,
    string Outcome,
    IReadOnlyList<TimelineEvent> Events)
{
    // How the step is named in the captions and chapters: "Step 2 · Click Bulk create".
    public string Label => $"Step {CaseStep ?? Index} · {Title}";
}
