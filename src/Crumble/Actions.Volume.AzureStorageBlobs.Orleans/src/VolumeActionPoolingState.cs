namespace _42.Crumble;

/// <summary>What the polling of a volume remembers. It is as small for millions of entities as for one.</summary>
/// <param name="SweptUntil">
/// The crumbs of all entities from before this time have started. It is where the span of the next sweep, or of the one
/// that runs, begins. <see langword="null"/> before the first start.
/// </param>
/// <param name="Sweep">The sweep that runs, or <see langword="null"/> between two sweeps.</param>
[GenerateSerializer]
internal sealed record VolumeActionPoolingState(
    [property: Id(0)] DateTimeOffset? SweptUntil,
    [property: Id(1)] VolumeSweep? Sweep = null);
