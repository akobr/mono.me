namespace _42.Testing.UI.Automation.Runtime.Models.Diff;

// The differences between the outputs of two recordings of one test, a base and a head, in the order of the head's steps
// and observations, the base's own ones where they were.
public sealed record OutputDiff(IReadOnlyList<OutputChange> Changes)
{
    // The observations with lines behind a cut, also those without a difference.
    public IReadOnlyList<OutputCut> Cuts { get; init; } = [];

    // Why the steps were paired by their numbers and not by their likeness; null when they were paired by likeness.
    public string? PairingNote { get; init; }

    // The number of differences that count (OutputChange.Counts), which is the number of changes of the test.
    public int Count => Changes.Count(change => change.Counts);

    public bool Same => Count == 0;
}
