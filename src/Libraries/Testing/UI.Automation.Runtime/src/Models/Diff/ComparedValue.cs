namespace _42.Testing.UI.Automation.Runtime.Models.Diff;

// What two recordings hold at one place of a step's output: the observation (Previous: its other name in the older
// recording), the path of the value inside it (null for the whole observation), what kind of a change a difference in it
// is, the lines of both, and the pairs of equal lines. Unless: the values that are told in place of a renamed command
// when they have the wrong one of two generated names.
internal sealed record ComparedValue(
    string Observation,
    string? Previous,
    string? Path,
    OutputChangeKind Kind,
    IReadOnlyList<ComparedLine> Older,
    IReadOnlyList<ComparedLine> Newer,
    IReadOnlyList<(int Older, int Newer)> Pairs,
    IReadOnlyList<ComparedValue>? Unless = null);
