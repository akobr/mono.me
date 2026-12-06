namespace _42.Platform.Storyteller.ChangeEvents;

// What caused the inherited changes of a record: the configuration written (Key) or the template written (TypeCode).
public sealed record class ChangeOrigin
{
    public required ChangeOriginKind Kind { get; init; }

    public string? Key { get; init; }

    public string? TypeCode { get; init; }

    public static ChangeOrigin Configuration(string annotationKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(annotationKey);
        return new ChangeOrigin { Kind = ChangeOriginKind.Configuration, Key = annotationKey };
    }

    public static ChangeOrigin Template(string typeCode)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(typeCode);
        return new ChangeOrigin { Kind = ChangeOriginKind.Template, TypeCode = typeCode };
    }
}
