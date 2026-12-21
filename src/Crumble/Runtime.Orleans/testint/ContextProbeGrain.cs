using Orleans;

namespace _42.Crumble.Runtime.Orleans.IntegrationTests;

public interface IContextProbeGrain : IGrainWithIntegerKey
{
    Task<string?> ContextKey();
}

/// <summary>A grain that is not a crumb, and tells the context key it sees.</summary>
public sealed class ContextProbeGrain(ICrumbExecutionContextProvider contextProvider) : Grain, IContextProbeGrain
{
    public Task<string?> ContextKey() => Task.FromResult(contextProvider.ContextKey);
}
