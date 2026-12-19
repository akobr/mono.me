namespace _42.Testing.UI.Automation.Reporting.Repository;

// A case file as RepositoryCaseParser read it: its path below the cases folder, the case (null when its front matter has
// no usable id and title) and the problems. A case whose body has a problem keeps its front matter and has no steps.
public sealed record RepositoryCaseFile(string Path, RepositoryCase? Case, IReadOnlyList<RepositoryCaseProblem> Problems)
{
    public bool IsValid => Case is not null && Problems.Count == 0;
}
