namespace _42.Monorepo.Cli.Commands.Release.Unattended;

/// <summary>
/// The ways to publish a release commit. The names are the values of the option <c>--publish</c>.
/// </summary>
public enum ReleasePublishing
{
    /// <summary>
    /// Pushes the commit to the current branch together with its tag.
    /// </summary>
    Push,

    /// <summary>
    /// Pushes the commit to a new branch and opens a pull request.
    /// </summary>
    Pr,

    /// <summary>
    /// Creates a new local branch with the commit, and pushes nothing.
    /// </summary>
    Branch,
}
