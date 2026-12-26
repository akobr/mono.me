namespace _42.Testing.UI.Automation.Runtime.Models.Diff;

// An observation of a step by its name in each recording, null in the one that has none. Renamed: they are one command
// with another name.
internal sealed record ObservationPair(string? Older, string? Newer, bool Renamed = false)
{
    public string Name => (Newer ?? Older)!;
}
