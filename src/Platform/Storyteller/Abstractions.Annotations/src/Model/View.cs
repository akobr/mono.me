namespace _42.Platform.Storyteller;

// A view of a project: an isolated catalog of annotations, configurations, templates and schemas.
public record class View
{
    public required string Name { get; init; }

    public string? Description { get; init; }

    // Null for a view that is not registered.
    public AuditStamp? Created { get; init; }

    // The view "default", which always exists.
    public bool IsDefault { get; init; }

    // False for a view found only in the data (discovery) or the implicit default view.
    public bool IsRegistered { get; init; }

    // The stamp of a deleted view; null on an active view. Only a list that asks for deleted views has them.
    public DeletionNotice? Deletion { get; init; }
}

public record class ViewCreate
{
    public required string Name { get; init; }

    public string? Description { get; init; }
}

public record class ViewUpdate
{
    public string? Description { get; init; }
}
