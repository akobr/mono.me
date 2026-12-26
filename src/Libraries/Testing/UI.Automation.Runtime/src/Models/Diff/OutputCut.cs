namespace _42.Testing.UI.Automation.Runtime.Models.Diff;

// An observation of a step with lines that the recording left out (Output:MaxLines) in the base or in the head: a
// difference in them is not seen.
public sealed record OutputCut(OutputChangeStep Step, string Observation);
