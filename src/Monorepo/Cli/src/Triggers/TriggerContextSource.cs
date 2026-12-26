namespace _42.Monorepo.Cli.Triggers;

/// <summary>
/// Where the range of commits comes from.
/// </summary>
public enum TriggerContextSource
{
    /// <summary>GitHub in a job of GitHub Actions, else a local run.</summary>
    Auto,

    /// <summary>The commits since the default branch, or since a given revision.</summary>
    Local,

    /// <summary>The event of a workflow run of GitHub Actions.</summary>
    GitHub,
}
