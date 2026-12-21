namespace _42.Testing.UI.Automation.Runtime.Models.Diff;

// One change between two output models (OutputModelDiff). Step: the step as a reader names it, "Step 2" by its case
// step, "Step 2 #2" for its second occurrence, its title for a step without a number, "Preparation" for index 0.
// Observation null: the step itself. PreviousObservation: the old name of a renamed command. Path: the value inside the
// observation, such as $.stdout; null for a whole step or observation. Before and After: lines of text, each side whole
// (OutputDiffMarkdown shows the lines that differ with their context).
public sealed record OutputChange(OutputChangeKind Kind, string Step, string? Observation, string? PreviousObservation, string? Path, IReadOnlyList<string> Before, IReadOnlyList<string> After);
