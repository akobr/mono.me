namespace _42.Monorepo.Cli.Triggers.Ranges;

/// <summary>
/// The commits that decide a plan.
/// </summary>
/// <param name="Base">The commit the files are compared with; null when it is unknown, then every item is affected.</param>
/// <param name="Head">The commit of the plan: its files, its configuration and its projects.</param>
public sealed record CommitRange(string? Base, string Head)
{
    /// <summary>
    /// Gets the last commit whose message counts. On a pull request the head is a merge commit that GitHub created.
    /// </summary>
    public string LastCommit { get; init; } = Head;

    /// <summary>
    /// Gets the reason why the base is unknown.
    /// </summary>
    public string? UnknownReason { get; init; }
}
