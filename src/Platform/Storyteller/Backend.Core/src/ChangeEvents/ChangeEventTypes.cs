namespace _42.Platform.Storyteller.ChangeEvents;

// The types of the change events: Prefix + {kind}.{change}. The list is open: clients ignore the types they do not know,
// so a new operation may bring a new type without a change of theirs.
public static class ChangeEventTypes
{
    public const string Prefix = "net.42for.storyteller.";

    // The names of the kinds, as the types and the "types" filters write them.
    public const string AnnotationKind = "annotation";
    public const string ConfigurationKind = "configuration";
    public const string KeyValueKind = "keyvalue";

    // The short types, without the prefix.
    public const string AnnotationCreated = "annotation.created";
    public const string AnnotationUpdated = "annotation.updated";
    public const string AnnotationDeleted = "annotation.deleted";
    public const string AnnotationRestored = "annotation.restored";
    public const string AnnotationPurged = "annotation.purged";
    public const string ConfigurationChanged = "configuration.changed";
    public const string KeyValueChanged = "keyvalue.changed";

    public static IReadOnlyList<string> ShortTypes { get; } =
    [
        AnnotationCreated,
        AnnotationUpdated,
        AnnotationDeleted,
        AnnotationRestored,
        AnnotationPurged,
        ConfigurationChanged,
        KeyValueChanged,
    ];

    public static IReadOnlyList<ChangeKind> Kinds { get; } = [ChangeKind.Annotation, ChangeKind.Configuration, ChangeKind.KeyValue];

    public static string ToFullType(string shortType)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(shortType);
        return Prefix + shortType;
    }

    // The short type of a full one; the value itself when it has no prefix.
    public static string ToShortType(string type)
    {
        ArgumentNullException.ThrowIfNull(type);
        return type.StartsWith(Prefix, StringComparison.Ordinal) ? type[Prefix.Length..] : type;
    }

    // The short type of an entry. Every configuration entry is configuration.changed and every key/value entry
    // keyvalue.changed; an annotation's operation names its type, a re-create is a create.
    public static string GetShortType(ChangeKind kind, string operation)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(operation);

        return kind switch
        {
            ChangeKind.Configuration => ConfigurationChanged,
            ChangeKind.KeyValue => KeyValueChanged,
            ChangeKind.Annotation => operation switch
            {
                ChangeOperations.Created or ChangeOperations.Recreated => AnnotationCreated,
                ChangeOperations.Updated => AnnotationUpdated,
                ChangeOperations.Deleted => AnnotationDeleted,
                ChangeOperations.Restored => AnnotationRestored,
                ChangeOperations.Purged => AnnotationPurged,

                // a newer operation gets its own type, which the open list allows
                _ => $"{AnnotationKind}.{operation.ToLowerInvariant()}",
            },
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown kind of change."),
        };
    }

    public static string GetFullType(ChangeKind kind, string operation)
    {
        return Prefix + GetShortType(kind, operation);
    }

    public static string GetKindName(ChangeKind kind)
    {
        return kind switch
        {
            ChangeKind.Annotation => AnnotationKind,
            ChangeKind.Configuration => ConfigurationKind,
            ChangeKind.KeyValue => KeyValueKind,
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown kind of change."),
        };
    }

    // A kind by its name (annotation, configuration, keyvalue), in any case.
    public static bool TryParseKind(string? value, out ChangeKind kind)
    {
        switch (value?.Trim().ToLowerInvariant())
        {
            case AnnotationKind:
                kind = ChangeKind.Annotation;
                return true;

            case ConfigurationKind:
                kind = ChangeKind.Configuration;
                return true;

            case KeyValueKind:
                kind = ChangeKind.KeyValue;
                return true;

            default:
                kind = default;
                return false;
        }
    }

    // The kind of a short or full type by its first segment, also for a type this version does not know; null when the
    // segment names no kind.
    public static ChangeKind? GetKind(string type)
    {
        ArgumentNullException.ThrowIfNull(type);
        var shortType = ToShortType(type);
        var separator = shortType.IndexOf('.', StringComparison.Ordinal);
        return separator > 0 && TryParseKind(shortType[..separator], out var kind) ? kind : null;
    }

    public static bool IsKnownShortType(string? value)
    {
        return value is not null && ShortTypes.Contains(value, StringComparer.Ordinal);
    }
}
