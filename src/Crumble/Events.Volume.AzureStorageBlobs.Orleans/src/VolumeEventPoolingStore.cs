namespace _42.Crumble;

/// <summary>
/// Keeps the position of a sweep in the state of the grain. Its records are others than the ones of the sweep, because the
/// stored data have their names, with the one of this assembly.
/// </summary>
internal sealed class VolumeEventPoolingStore(IPersistentState<VolumeEventPoolingState> persistence) : IVolumeSweepStore
{
    public VolumePosition? Position
    {
        get => persistence.State is { SweptUntil: { } sweptUntil, Sweep: var sweep }
            ? new VolumePosition(sweptUntil, sweep is null ? null : new RunningSweep(sweep.Until, sweep.Prefixes, sweep.ContinuationToken))
            : null;
        set => persistence.State = new VolumeEventPoolingState(
            value?.SweptUntil,
            value?.Sweep is { } sweep ? new VolumeSweep(sweep.Until, sweep.Prefixes, sweep.ContinuationToken) : null);
    }

    public Task WriteAsync() => persistence.WriteStateAsync();
}
