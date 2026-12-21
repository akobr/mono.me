namespace _42.Testing.UI.Automation.Runtime.Models.Diff;

// What a change between two output models is: a step or an observation only in the head, one only in the base, or a
// value that differs (also the name of a renamed command).
public enum OutputChangeKind
{
    Added,
    Removed,
    Changed,
}
