namespace _42.Testing.UI.Automation.Runtime.Models.Diff;

// Answers whether the change of a commit is in the history of head, for the base of an output diff (GitCommitAncestry).
// Never throws: what it cannot tell is Unknown.
public interface ICommitAncestry
{
    CommitAncestry Of(string commit, string head);
}
