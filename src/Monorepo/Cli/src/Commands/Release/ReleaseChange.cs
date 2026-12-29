namespace _42.Monorepo.Cli.Commands.Release;

/// <summary>
/// The effect of a change on the version, from the smallest one.
/// </summary>
public enum ReleaseChange
{
    None,
    Patch,
    Minor,
    Major,
}
