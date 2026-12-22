using Orleans;
using Orleans.Runtime;

namespace _42.Crumble.Runtime.Orleans.IntegrationTests;

/// <summary>
/// A chain of three crumbs, each reporting the execution context it runs under: <see cref="Enter"/> adds a flag and
/// a property, <see cref="Relay"/> adds one more flag, and <see cref="Report"/> is a synchronised crumb, so it can be
/// placed on another silo than the two before it. <see cref="Switch"/> calls under another key, and
/// <see cref="AskGrain"/> calls a grain that is not a crumb.
/// </summary>
public class ContextCrumbs(
    IContextCrumbsExecutor executor,
    ICrumbExecutionContextProvider contextProvider,
    IVolumeClient volume,
    ILocalSiloDetails silo,
    IGrainFactory grains)
{
    public const string RelayFlag = "relayed";

    [Crumb]
    public async Task<ContextReport[]> Enter(ContextRequest request)
    {
        var context = contextProvider.GetExecutionContext();

        if (request.Flag is not null)
        {
            context.Flags.Add(request.Flag);
        }

        if (request.Property is not null)
        {
            context.Properties[ContextRequest.PropertyName] = request.Property;
        }

        if (request.LaterFlag is not null || request.LaterProperty is not null)
        {
            await ChangeLaterAsync(context, request);
        }

        var own = ContextReport.Of(contextProvider, volume, silo);
        await Rendezvous.Arrive(request.Meeting, request.Parties);
        return [own, .. await executor.Relay()];
    }

    [Crumb]
    public async Task<ContextReport[]> Relay()
    {
        contextProvider.GetExecutionContext().Flags.Add(RelayFlag);
        var own = ContextReport.Of(contextProvider, volume, silo);
        await Task.Yield();
        return [own, await executor.Report()];
    }

    [Crumb(IsSingleAndSynchronized = true)]
    public ContextReport Report() => ContextReport.Of(contextProvider, volume, silo);

    /// <summary>Calls <see cref="Report"/> under <paramref name="contextKey"/>, with an executor of its own.</summary>
    [Crumb]
    public Task<ContextReport> Switch(string contextKey)
    {
        contextProvider.GetExecutionContext().Flags.Add("switched");
        var other = new ContextCrumbsExecutor(grains, CrumbExecutionContextProvider.FromContextKey(contextKey));
        return other.Report();
    }

    /// <summary>The context key and silo before, inside and after a call to a grain that is not a crumb.</summary>
    [Crumb]
    public async Task<ProbeReport[]> AskGrain(Guid probe)
    {
        var before = new ProbeReport(contextProvider.ContextKey, silo.SiloAddress.ToString());
        var inside = await grains.GetGrain<IContextProbeGrain>(probe).Probe();
        return [before, inside, before with { ContextKey = contextProvider.ContextKey }];
    }

    /// <summary>Changes the context in an awaited method, after an await: the change is not made in the crumb's flow.</summary>
    private static async Task ChangeLaterAsync(ICrumbExecutionContext context, ContextRequest request)
    {
        await Task.Yield();

        if (request.LaterFlag is not null)
        {
            if (request.Flag is not null)
            {
                context.Flags.Remove(request.Flag);
            }

            context.Flags.Add(request.LaterFlag);
        }

        if (request.LaterProperty is not null)
        {
            context.Properties[ContextRequest.PropertyName] = request.LaterProperty;
        }
    }
}
