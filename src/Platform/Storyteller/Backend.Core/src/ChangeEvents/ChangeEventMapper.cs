namespace _42.Platform.Storyteller.ChangeEvents;

// Turns a change record into its CloudEvents, one per entry, in the entries' order. Pure: the same record gives the same
// events (ids included), so a record processed twice gives duplicates a consumer recognizes. The events carry only what
// the record names, never anything else; the sequence is left to the log.
public sealed class ChangeEventMapper
{
    public IReadOnlyList<ChangeCloudEvent> Map(ChangeRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        var recordId = GetRecordGuid(record.Id);
        var source = GetSource(record.Organization, record.Project, record.View);
        var time = record.Time.ToUniversalTime();
        var origin = ToEventOrigin(record.Origin);
        var actor = ToEventActor(record.Actor);
        var events = new List<ChangeCloudEvent>(record.Changes.Count);

        for (var index = 0; index < record.Changes.Count; index++)
        {
            var entry = record.Changes[index];

            events.Add(new ChangeCloudEvent
            {
                Id = $"{recordId}-{index}",
                Source = source,
                Type = ChangeEventTypes.GetFullType(entry.Kind, entry.Operation),
                Subject = entry.Key,
                Time = time,
                Data = new ChangeEventData
                {
                    Operation = entry.Operation,
                    Cause = entry.Cause,
                    Version = entry.Version,
                    Protection = entry.Protection,
                    Origin = origin,
                    DeletionId = entry.DeletionId,
                    Actor = actor,
                },
            });
        }

        return events;
    }

    // /organizations/{organization}/projects/{project}/views/{view}
    public static string GetSource(string organization, string project, string view)
    {
        return $"/organizations/{Uri.EscapeDataString(organization)}/projects/{Uri.EscapeDataString(project)}/views/{Uri.EscapeDataString(view)}";
    }

    // The GUID of a record id "chg.{guid}"; an id without the prefix stays as it is.
    public static string GetRecordGuid(string recordId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(recordId);
        return recordId.StartsWith(ChangeRecordIds.Prefix, StringComparison.Ordinal)
            ? recordId[ChangeRecordIds.Prefix.Length..]
            : recordId;
    }

    private static ChangeEventOrigin? ToEventOrigin(ChangeOrigin? origin)
    {
        return origin is null
            ? null
            : new ChangeEventOrigin { Kind = origin.Kind, Key = origin.Key, TypeCode = origin.TypeCode };
    }

    private static ChangeEventActor? ToEventActor(ChangeActor? actor)
    {
        return actor is null
            ? null
            : new ChangeEventActor { Kind = actor.Kind, Id = actor.Id, Via = actor.Via, ViaClient = actor.ViaClient };
    }
}
