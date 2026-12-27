using System.Globalization;
using Azure.Data.Tables;

namespace _42.Crumble;

public enum CrumbState
{
    Enqueued = 0,
    Executing,
    Completed,
    Failed,
}

/// <summary>One run of a crumb.</summary>
/// <param name="Date">The day when the id was made. The run can have started later.</param>
/// <param name="CrumbId">The id of the run.</param>
/// <param name="CrumbKey">The key of the crumb.</param>
/// <param name="ContextKey">The context key that the crumb ran under.</param>
/// <param name="VolumeKey">The volume that started the chain of crumbs, or <see langword="null"/>. A path in the input is right only there.</param>
/// <param name="EventType">The type of the event that started the chain of crumbs, or <see langword="null"/>, see <see cref="EventKeys"/>.</param>
/// <param name="EventId">Which event of this type it was, or <see langword="null"/>.</param>
/// <param name="State">How far the run is, or how it ended.</param>
/// <param name="ExecutionStartedUtc">When the run started.</param>
/// <param name="ExecutionDuration">How long the run took, with the record of its beginning. Zero until it has ended.</param>
/// <param name="Input">What the journal did with the input.</param>
/// <param name="Output">What the journal did with the output.</param>
public record CrumbRecordEntity(
    DateOnly Date,
    Guid CrumbId,
    string CrumbKey,
    string ContextKey,
    string? VolumeKey,
    string? EventType,
    string? EventId,
    CrumbState State,
    DateTimeOffset ExecutionStartedUtc,
    TimeSpan ExecutionDuration,
    CrumbPayload Input,
    CrumbPayload Output)
{
    public static CrumbRecordEntity FromTableEntity(TableEntity e) => new(
        DateOnly.ParseExact(e.PartitionKey, "yyyy-MM-dd", CultureInfo.InvariantCulture),
        Guid.ParseExact(e.RowKey, "D"),
        e.GetString("CrumbKey")!,
        e.GetString("ContextKey")!,
        e.GetString("VolumeKey"),
        e.GetString("EventType"),
        e.GetString("EventId"),
        (CrumbState)e.GetInt32("State")!,
        e.GetDateTimeOffset("ExecutionStartedUtc")!.Value,
        TimeSpan.ParseExact(e.GetString("ExecutionDuration"), "G", CultureInfo.InvariantCulture),
        GetPayload(e, "Input"),
        GetPayload(e, "Output"));

    public TableEntity ToTableEntity()
    {
        var entity = ToEndEntity(Date, CrumbId, State, ExecutionDuration, Output);
        entity["CrumbKey"] = CrumbKey;
        entity["ContextKey"] = ContextKey;
        entity["VolumeKey"] = VolumeKey;
        entity["EventType"] = EventType;
        entity["EventId"] = EventId;
        entity["ExecutionStartedUtc"] = ExecutionStartedUtc;
        SetPayload(entity, "Input", Input);
        return entity;
    }

    /// <summary>Only what the end of a run changes.</summary>
    internal static TableEntity ToEndEntity(DateOnly date, Guid crumbId, CrumbState state, TimeSpan duration, CrumbPayload output)
    {
        var entity = new TableEntity(JournalStorage.GetPartitionKey(date), JournalStorage.GetRowKey(crumbId))
        {
            ["State"] = (int)state, // Azure Tables has no enums and refuses one
            ["ExecutionDuration"] = duration.ToString("G", CultureInfo.InvariantCulture),
        };
        SetPayload(entity, "Output", output);
        return entity;
    }

    private static CrumbPayload GetPayload(TableEntity entity, string part) => new(
        (CrumbPayloadState)entity.GetInt32(part + "State")!,
        entity.GetString(part + "Type"),
        entity.GetInt64(part + "Size"));

    private static void SetPayload(TableEntity entity, string part, CrumbPayload payload)
    {
        entity[part + "State"] = (int)payload.State;
        entity[part + "Type"] = payload.Type;
        entity[part + "Size"] = payload.Size;
    }
}
