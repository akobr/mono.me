using System.Collections.Concurrent;
using Orleans;
using Orleans.Runtime;
using Orleans.Storage;

namespace _42.Crumble.Runtime.Orleans.IntegrationTests;

/// <summary>A grain storage of one test, which outlives a cluster. It is for states that nobody changes, as records are.</summary>
internal sealed class KeptStates : IGrainStorage
{
    private readonly ConcurrentDictionary<(GrainId Grain, string StateName), object> _states = new();

    /// <summary>Gets or sets what happens before a state is written.</summary>
    public Func<Task> OnWrite { get; set; } = static () => Task.CompletedTask;

    /// <returns>The state that is stored for the grain with the key, or <see langword="null"/>.</returns>
    public T? Find<T>(string grainKey)
        where T : class
    {
        return _states.Where(state => state.Key.Grain.Key.ToString() == grainKey).Select(static state => state.Value).OfType<T>().SingleOrDefault();
    }

    public Task ReadStateAsync<T>(string stateName, GrainId grainId, IGrainState<T> grainState)
    {
        if (_states.TryGetValue((grainId, stateName), out var state))
        {
            grainState.State = (T)state;
            grainState.RecordExists = true;
        }

        return Task.CompletedTask;
    }

    public async Task WriteStateAsync<T>(string stateName, GrainId grainId, IGrainState<T> grainState)
    {
        await OnWrite();
        _states[(grainId, stateName)] = grainState.State!;
        grainState.RecordExists = true;
    }

    public Task ClearStateAsync<T>(string stateName, GrainId grainId, IGrainState<T> grainState) => throw new NotSupportedException();
}
