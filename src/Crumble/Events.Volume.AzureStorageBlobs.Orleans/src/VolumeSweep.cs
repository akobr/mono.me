namespace _42.Crumble;

/// <summary>How far a sweep has come.</summary>
/// <param name="Until">The end of its span. An entity of this time or later belongs to the next sweep.</param>
/// <param name="Prefixes">The prefixes that are left. The first one is the one of the next page.</param>
/// <param name="ContinuationToken">Where the next page begins, or <see langword="null"/> at the begin of a prefix.</param>
[GenerateSerializer]
internal sealed record VolumeSweep(
    [property: Id(0)] DateTimeOffset Until,
    [property: Id(1)] string[] Prefixes,
    [property: Id(2)] string? ContinuationToken);
