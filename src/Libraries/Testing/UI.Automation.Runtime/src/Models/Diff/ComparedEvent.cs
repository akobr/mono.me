namespace _42.Testing.UI.Automation.Runtime.Models.Diff;

// An action or a check of a step for the comparison: Key is its kind, its normalised text and whether it passed, by which
// two events are the same, and Names are the generated names that the normalisation replaced in it.
internal sealed record ComparedEvent(string Key, IReadOnlyList<string> Names);
