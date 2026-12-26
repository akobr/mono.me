namespace _42.Testing.UI.Automation.Runtime.Models.Diff;

// A step of the comparison (StepPairs): its side in each recording, null in the one that has none. Counterpart: of a
// Replaced row the step of the other recording that it replaces, or that replaces it, which has a row of its own.
internal sealed record StepRow(ComparedStep? Older, ComparedStep? Newer, StepStatus Status, ComparedStep? Counterpart = null)
{
    // The step that names the row: the newer recording's, and the older one's for a step that only it has.
    public OutputChangeStep Step => (Newer ?? Older)!.Step;
}
