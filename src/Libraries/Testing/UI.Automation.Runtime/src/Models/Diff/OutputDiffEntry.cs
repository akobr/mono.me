namespace _42.Testing.UI.Automation.Runtime.Models.Diff;

// One test of an output diff report, by its test ("<Class>.<Method>", as RecordingSelection.NameOf names it), its
// variant ($name), its case (the case system's canonical id, or the first link in the folder mode) and its layout
// (desktop, phone, or null without a page). Base: the name of the base's set, or its folder in the folder mode. Note:
// why the status is what it is, when that is not plain. Diff: the changes, null without a base.
public sealed record OutputDiffEntry(string Test, string? Variant, string? Case, string? Layout, OutputDiffStatus Status, string? Base, string? Note, OutputDiff? Diff)
{
    // The two recordings as a link of the recording player names them (#2SP/TC-105/compare/<newer>/<older>): the name of
    // a published set without its case, such as 20261224-3e91e25 or 20261225-e9d67c1-maximum_raised. Null when not known.
    // Newer is the set that the head's recording is published as, whether it was published or not.
    public string? Older { get; init; }

    public string? Newer { get; init; }
}
