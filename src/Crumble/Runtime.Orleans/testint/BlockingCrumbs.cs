using Orleans;
using Orleans.Runtime;

namespace _42.Crumble.Runtime.Orleans.IntegrationTests;

/// <summary>
/// Crumbs that return no task, so they can only wait for a call by blocking. Each wait has a limit: without one, a crumb
/// that hangs would hold its silo and the end of the tests too.
/// </summary>
public class BlockingCrumbs(
    IFlowClient flow,
    IBlockingCrumbsExecutor executor,
    IContextCrumbsExecutor contextCrumbs,
    ICrumbExecutionContextProvider contextProvider,
    IVolumeClient volume,
    ILocalSiloDetails silo,
    IGrainFactory grains)
{
    private static readonly ConcurrencyMeter AloneMeter = new();

    public static int MostRunningAlone => AloneMeter.MostRunning;

    /// <summary>Makes the call and tells whether it ended in time.</summary>
    [Crumb]
    public bool WaitFor(BlockingCall call)
    {
        Task task = call switch
        {
            BlockingCall.ExecuteByKey => flow.ExecuteCrumbAsync(CrumbKeys.BlockingCrumbs.Pause),
            BlockingCall.ExecuteByKeyWithInput => flow.ExecuteCrumbAsync(CrumbKeys.BlockingCrumbs.PauseWithInput, "a"),
            BlockingCall.ExecuteByKeyWithOutput => flow.ExecuteCrumbAsync<string>(CrumbKeys.BlockingCrumbs.Read),
            BlockingCall.ExecuteByKeyWithInputAndOutput => flow.ExecuteCrumbAsync<string, string>(CrumbKeys.BlockingCrumbs.ReadInput, "a"),
            BlockingCall.ExecuteByName => flow.ExecuteCrumbAsync(Pause),
            BlockingCall.ExecuteByNameWithInputAndOutput => flow.ExecuteCrumbAsync<string, string>(ReadInput, "a"),
            BlockingCall.StartByKey => flow.StartCrumbAsync(CrumbKeys.BlockingCrumbs.Pause),
            BlockingCall.StartByKeyWithInput => flow.StartCrumbAsync(CrumbKeys.BlockingCrumbs.PauseWithInput, "a"),
            BlockingCall.StartByName => flow.StartCrumbAsync(Pause),
            BlockingCall.Executor => executor.ReadInput("a"),
            BlockingCall.SynchronizedCrumb => executor.Alone(),
            BlockingCall.GrainThatIsNoCrumb => grains.GetGrain<IContextProbeGrain>(Guid.NewGuid()).Probe(),
            BlockingCall.AsyncMethodOfItsOwn => Read(),
            _ => throw new ArgumentOutOfRangeException(nameof(call), call, null),
        };

        return task.Wait(Rendezvous.Timeout);
    }

    /// <summary>The first crumb of a chain as <see cref="ContextCrumbs.Enter"/>, which waits for the others by blocking.</summary>
    [Crumb]
    public ContextReport[] Enter(ContextRequest request)
    {
        var context = contextProvider.GetExecutionContext();
        context.Flags.Add(request.Flag!);
        context.Properties[ContextRequest.PropertyName] = request.Property!;

        var others = contextCrumbs.Relay().WaitAsync(Rendezvous.Timeout).GetAwaiter().GetResult();
        return [ContextReport.Of(contextProvider, volume, silo), .. others];
    }

    [Crumb]
    public void WaitForFailure()
    {
        flow.ExecuteCrumbAsync(CrumbKeys.StartedCrumbs.Fail).WaitAsync(Rendezvous.Timeout).GetAwaiter().GetResult();
    }

    [Crumb(IsSingleAndSynchronized = true)]
    public void Alone()
    {
        AloneMeter.PassAsync().WaitAsync(Rendezvous.Timeout).GetAwaiter().GetResult();
    }

    [Crumb]
    public Task Pause() => Task.Delay(10);

    [Crumb]
    public Task PauseWithInput(string input) => Task.Delay(10);

    [Crumb]
    public async Task<string> Read()
    {
        await Task.Delay(10);
        return "read";
    }

    [Crumb]
    public async Task<string> ReadInput(string input)
    {
        await Task.Delay(10);
        return input;
    }
}
