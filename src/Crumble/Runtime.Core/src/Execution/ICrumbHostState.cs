namespace _42.Crumble;

/// <summary>
/// Says whether a host of one process takes calls of crumbs now. Its events ask before they take a message or an occurrence,
/// which would be lost or counted as failed when no crumb can run.
/// </summary>
public interface ICrumbHostState
{
    bool TakesCalls { get; }
}
