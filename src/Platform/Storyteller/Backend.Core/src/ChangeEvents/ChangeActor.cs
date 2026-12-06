namespace _42.Platform.Storyteller.ChangeEvents;

// Who made a change: the reference of an AuditActor without its display name, which a record never keeps.
public sealed record class ChangeActor
{
    public required AuditActorKind Kind { get; init; }

    public required string Id { get; init; }

    public string? Via { get; init; }

    public string? ViaClient { get; init; }

    public static ChangeActor? From(AuditActor? actor)
    {
        return actor is null
            ? null
            : new ChangeActor
            {
                Kind = actor.Kind,
                Id = actor.Id,
                Via = actor.Via,
                ViaClient = actor.ViaClient,
            };
    }
}
