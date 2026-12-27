namespace _42.Platform.Storyteller.Features;

// The last known plan of an organization, kept on its access point. It decides while the documents of the plans can't be
// read, and it is how the API knows when a feature ended: the documents say only what the organization has now.
// Dictionaries without null values, because the serializers of the backend disagree about those.
public sealed record OrganizationPlanRecord
{
    // The name of the plan.
    public string? Plan { get; init; }

    // The features it had, the ones of its add-ons too.
    public IReadOnlyList<string> Features { get; init; } = [];

    // When one of them ends, for those with an end.
    public IReadOnlyDictionary<string, DateTimeOffset> ExpiresAt { get; init; } = new Dictionary<string, DateTimeOffset>();

    // The features it had before and lost, with the time.
    public IReadOnlyDictionary<string, DateTimeOffset> EndedAt { get; init; } = new Dictionary<string, DateTimeOffset>();

    // A document assigned the plan or an add-on. When it is gone later, nothing says when that was.
    public bool IsAssigned { get; init; }

    // When this was recorded. A later change of a document, or of the type of the organization, is when a feature ended.
    public DateTimeOffset SeenAt { get; init; }

    // The same but for the time it was seen, so it needs no write.
    public bool SaysTheSameAs(OrganizationPlanRecord? other)
    {
        return other is not null
            && string.Equals(Plan, other.Plan, StringComparison.Ordinal)
            && IsAssigned == other.IsAssigned
            && (Features ?? []).ToHashSet(StringComparer.Ordinal).SetEquals(other.Features ?? [])
            && IsSame(ExpiresAt, other.ExpiresAt)
            && IsSame(EndedAt, other.EndedAt);
    }

    private static bool IsSame(IReadOnlyDictionary<string, DateTimeOffset>? left, IReadOnlyDictionary<string, DateTimeOffset>? right)
    {
        return (left?.Count ?? 0) == (right?.Count ?? 0)
            && (left is null || left.All(pair => right!.TryGetValue(pair.Key, out var value) && value == pair.Value));
    }
}
