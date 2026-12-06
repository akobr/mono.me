namespace _42.Platform.Storyteller.ChangeEvents;

// One changed key of a change record; it becomes one event. Only names and numbers: never a value or any content. The
// kind is per entry, so one record holds an annotation's delete and its configuration's.
public sealed record class ChangeEntry
{
    public required ChangeKind Kind { get; init; }

    // The annotation key (annotations, configurations) or the key of the pair (key/values).
    public required string Key { get; init; }

    // One of ChangeOperations; an open set.
    public required string Operation { get; init; }

    public required ChangeCause Cause { get; init; }

    // Configurations written and key/values: the version written (a clear names the archived one).
    public ulong? Version { get; init; }

    // Key/values: the protection level of the pair.
    public KeyValueProtection? Protection { get; init; }

    // Annotation deletes and restores, and their configuration entries.
    public string? DeletionId { get; init; }

    public static ChangeEntry ForAnnotation(string key, string operation, ChangeCause cause = ChangeCause.Direct, string? deletionId = null)
    {
        return new ChangeEntry
        {
            Kind = ChangeKind.Annotation,
            Key = key,
            Operation = operation,
            Cause = cause,
            DeletionId = deletionId,
        };
    }

    public static ChangeEntry ForConfiguration(string key, string operation, ChangeCause cause = ChangeCause.Direct, ulong? version = null, string? deletionId = null)
    {
        return new ChangeEntry
        {
            Kind = ChangeKind.Configuration,
            Key = key,
            Operation = operation,
            Cause = cause,
            Version = version,
            DeletionId = deletionId,
        };
    }

    public static ChangeEntry ForKeyValue(string key, string operation, ulong? version = null, KeyValueProtection? protection = null)
    {
        return new ChangeEntry
        {
            Kind = ChangeKind.KeyValue,
            Key = key,
            Operation = operation,
            Cause = ChangeCause.Direct,
            Version = version,
            Protection = protection,
        };
    }
}
