namespace _42.Testing.UI.Automation.Runtime.Models.Diff;

// The changes between the output models of one test, a base and a head, in the order of the head's steps and
// observations; the base's own ones where they were.
public sealed record OutputDiff(IReadOnlyList<OutputChange> Changes)
{
    public bool Same => Changes.Count == 0;
}
