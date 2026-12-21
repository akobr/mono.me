namespace _42.Testing.UI.Automation.Runtime.Models.Diff;

// Whether the change of a commit is in the history of another (ICommitAncestry): Unknown when git cannot say, e.g. for a
// commit it does not know.
public enum CommitAncestry
{
    Unknown,
    Ancestor,
    NotAncestor,
}
