using System.Diagnostics.CodeAnalysis;

namespace _42.Platform.Storyteller.ChangeEvents;

// A "types" filter of the watch and of a webhook: kinds (annotation, configuration, keyvalue), which take every type of
// the kind, also one added later, and short types (configuration.changed), which take that type only.
public sealed class ChangeEventTypeFilter
{
    private readonly HashSet<ChangeKind> _wholeKinds;
    private readonly HashSet<string> _types;

    private ChangeEventTypeFilter(IEnumerable<ChangeKind> wholeKinds, IEnumerable<string> shortTypes)
    {
        _wholeKinds = [.. wholeKinds];
        _types = new HashSet<string>(shortTypes.Select(ChangeEventTypes.ToFullType), StringComparer.Ordinal);
        Kinds = _wholeKinds
            .Concat(_types.Select(type => ChangeEventTypes.GetKind(type)).OfType<ChangeKind>())
            .ToHashSet();
    }

    // Every type of every kind.
    public static ChangeEventTypeFilter All { get; } = new(ChangeEventTypes.Kinds, []);

    // The kinds the filter selects any type of, which decide the read access it needs.
    public IReadOnlySet<ChangeKind> Kinds { get; }

    public static ChangeEventTypeFilter ForKinds(IEnumerable<ChangeKind> kinds)
    {
        ArgumentNullException.ThrowIfNull(kinds);
        return new ChangeEventTypeFilter(kinds, []);
    }

    // A comma-separated value; null or blank gives no filter (the caller's default). False with the first value that is
    // neither a kind nor a known short type.
    public static bool TryParse(string? value, out ChangeEventTypeFilter? filter, [NotNullWhen(false)] out string? invalidValue)
    {
        filter = null;
        invalidValue = null;

        if (string.IsNullOrWhiteSpace(value))
        {
            return true;
        }

        return TryParse(value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries), out filter, out invalidValue);
    }

    // A list of values, as a webhook stores them; an empty list gives no filter.
    public static bool TryParse(IEnumerable<string> values, out ChangeEventTypeFilter? filter, [NotNullWhen(false)] out string? invalidValue)
    {
        ArgumentNullException.ThrowIfNull(values);
        filter = null;
        invalidValue = null;

        var kinds = new List<ChangeKind>();
        var shortTypes = new List<string>();

        foreach (var value in values.Select(value => value.Trim()).Where(value => value.Length > 0))
        {
            var normalized = value.ToLowerInvariant();

            if (ChangeEventTypes.TryParseKind(normalized, out var kind))
            {
                kinds.Add(kind);
            }
            else if (ChangeEventTypes.IsKnownShortType(normalized))
            {
                shortTypes.Add(normalized);
            }
            else
            {
                invalidValue = value;
                return false;
            }
        }

        if (kinds.Count > 0 || shortTypes.Count > 0)
        {
            filter = new ChangeEventTypeFilter(kinds, shortTypes);
        }

        return true;
    }

    // A full type, as the events carry it.
    public bool Matches(string type)
    {
        ArgumentNullException.ThrowIfNull(type);
        return _types.Contains(type)
               || (ChangeEventTypes.GetKind(type) is { } kind && _wholeKinds.Contains(kind));
    }

    // The filter restricted to the given kinds, for a caller that may read only those.
    public ChangeEventTypeFilter Restrict(IEnumerable<ChangeKind> kinds)
    {
        ArgumentNullException.ThrowIfNull(kinds);
        var allowed = kinds.ToHashSet();
        return new ChangeEventTypeFilter(
            _wholeKinds.Where(allowed.Contains),
            _types.Where(type => ChangeEventTypes.GetKind(type) is { } kind && allowed.Contains(kind)).Select(ChangeEventTypes.ToShortType));
    }
}
