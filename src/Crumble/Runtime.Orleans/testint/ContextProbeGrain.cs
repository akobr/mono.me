using Orleans;
using Orleans.Placement;
using Orleans.Runtime;

namespace _42.Crumble.Runtime.Orleans.IntegrationTests;

public interface IContextProbeGrain : IGrainWithGuidKey
{
    Task<ProbeReport> Probe();
}

/// <summary>
/// A grain that is not a crumb, and tells the context key it sees. It is placed on the silo of its caller, so a new key
/// gives an activation that the calling crumb creates on its own silo.
/// </summary>
[PreferLocalPlacement]
public sealed class ContextProbeGrain(ICrumbExecutionContextProvider contextProvider, ILocalSiloDetails silo)
    : Grain, IContextProbeGrain
{
    public Task<ProbeReport> Probe() => Task.FromResult(new ProbeReport(contextProvider.ContextKey, silo.SiloAddress.ToString()));
}
