using System.Collections.Concurrent;
using Orleans;
using Orleans.Runtime;
using Orleans.Storage;

namespace _42.Crumble.Runtime.Orleans.IntegrationTests;

/// <summary>
/// The default grain storage of the silos, in the memory of this process. It serializes a state as the Redis storage does,
/// and remembers what each grain has read and written.
/// </summary>
public sealed class StateStore(IGrainStorageSerializer serializer) : IGrainStorage
{
    private static readonly ConcurrentDictionary<(GrainId Grain, string StateName), BinaryData> Records = new();
    private static readonly ConcurrentQueue<(GrainId Grain, object State)> Reads = new();
    private static readonly ConcurrentQueue<(GrainId Grain, object State)> Writes = new();

    /// <summary>The states that <paramref name="grain"/> found in the storage, without the reads that found none.</summary>
    public static IEnumerable<object> ReadBy(IAddressable grain) => StatesOf(grain, Reads);

    public static IEnumerable<object> WrittenBy(IAddressable grain) => StatesOf(grain, Writes);

    public Task ReadStateAsync<T>(string stateName, GrainId grainId, IGrainState<T> grainState)
    {
        if (Records.TryGetValue((grainId, stateName), out var record))
        {
            grainState.State = serializer.Deserialize<T>(record);
            grainState.RecordExists = true;
            Reads.Enqueue((grainId, grainState.State!));
        }

        return Task.CompletedTask;
    }

    public Task WriteStateAsync<T>(string stateName, GrainId grainId, IGrainState<T> grainState)
    {
        Records[(grainId, stateName)] = serializer.Serialize(grainState.State);
        grainState.RecordExists = true;
        Writes.Enqueue((grainId, grainState.State!));
        return Task.CompletedTask;
    }

    public Task ClearStateAsync<T>(string stateName, GrainId grainId, IGrainState<T> grainState)
    {
        Records.TryRemove((grainId, stateName), out _);
        grainState.State = Activator.CreateInstance<T>();
        grainState.RecordExists = false;
        return Task.CompletedTask;
    }

    private static IEnumerable<object> StatesOf(IAddressable grain, IEnumerable<(GrainId Grain, object State)> states)
    {
        var id = grain.GetGrainId();
        return states.Where(entry => entry.Grain == id).Select(static entry => entry.State);
    }
}
