namespace _42.Testing.UI.Automation.Runtime.Models.Diff;

// A line of an output model for the comparison: Line as the file has it, Key its normalised text, by which two lines are
// the same, and Names the generated names that the normalisation replaced in it.
internal sealed record ComparedLine(string Line, string Key, IReadOnlyList<string> Names);
