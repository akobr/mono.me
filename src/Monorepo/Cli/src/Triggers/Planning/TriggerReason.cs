namespace _42.Monorepo.Cli.Triggers.Planning;

public sealed record TriggerReason(ReasonKind Kind)
{
    /// <summary>
    /// Gets the changed file.
    /// </summary>
    public string? File { get; init; }

    /// <summary>
    /// Gets the newest commit of the range that touched the file, or the commit that names the item.
    /// </summary>
    public string? Commit { get; init; }

    /// <summary>
    /// Gets the affected item that this one uses. Its own reasons are the next step of the chain.
    /// </summary>
    public string? Via { get; init; }

    /// <summary>
    /// Gets the file that contains the reference: a project file, or <c>mrepo.json</c>.
    /// </summary>
    public string? From { get; init; }
}
