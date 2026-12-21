namespace _42.Testing.UI.Automation.Runtime.Models.Diff;

// The output of a test against its base: the same, changed, new (no base), or unread (the base or the head could not be
// read; its note says why). output-diff.json writes the names in lower case.
public enum OutputDiffStatus
{
    Same,
    Changed,
    New,
    Unread,
}
