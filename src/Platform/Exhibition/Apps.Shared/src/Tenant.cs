using _42.Platform.Storyteller;

namespace _42.Platform.Exhibition.Apps.Shared;

// One tenant of an application: an AppUsage of its Solution, as the directory read it. The names are the segments of
// the key, exe.{company}.{application}.{department}.
public sealed record Tenant
{
    // The annotation key with its dots, exe.acme.crm.rocket-skates. A caller names a tenant by it.
    public required string Key { get; init; }

    public required string Company { get; init; }

    public required string Application { get; init; }

    public required string Department { get; init; }

    public string? Title { get; init; }

    public IReadOnlyList<string> Labels { get; init; } = [];

    public bool IsDisabled { get; init; }

    public DateTimeOffset? ValidFrom { get; init; }

    public DateTimeOffset? ExpiresAt { get; init; }

    // The status moves with the clock (a date that passes), so it is told for a time and never stored.
    public AnnotationStatus GetStatus(DateTimeOffset now)
    {
        return AnnotationStatusExtensions.GetStatus(IsDisabled, ValidFrom, ExpiresAt, now);
    }
}
