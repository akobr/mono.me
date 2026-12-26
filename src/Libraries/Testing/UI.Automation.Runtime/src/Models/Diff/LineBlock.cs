namespace _42.Testing.UI.Automation.Runtime.Models.Diff;

// A run of changed lines of one value: the older recording's lines that are gone and the newer one's that came. At: the
// position in the newer lines where it is; Toast: it is inside a region of toasts; Before and After: the unchanged lines
// around it.
internal sealed record LineBlock(
    OutputChangeReason? Why,
    bool Toast,
    int At,
    IReadOnlyList<ComparedLine> Removed,
    IReadOnlyList<ComparedLine> Added,
    IReadOnlyList<ComparedLine> Before,
    IReadOnlyList<ComparedLine> After);
