namespace _42.Monorepo.Cli.Triggers.Planning;

public enum ReasonKind
{
    /// <summary>A file of the item changed.</summary>
    Changed,

    /// <summary>A file changed that the item reads from another place.</summary>
    Input,

    /// <summary>A file changed that every item uses.</summary>
    Shared,

    /// <summary>A file changed that applies to everything below its folder.</summary>
    Inherited,

    /// <summary>The item uses another affected item.</summary>
    Dependency,

    /// <summary>The range is unknown, so every item counts as affected.</summary>
    Everything,

    /// <summary>A release commit names the item, or an item that contains it.</summary>
    Release,

    /// <summary>A commit asks for the event with a trailer.</summary>
    Requested,
}
