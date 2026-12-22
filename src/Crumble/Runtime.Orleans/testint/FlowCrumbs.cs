namespace _42.Crumble.Runtime.Orleans.IntegrationTests;

/// <summary>Crumbs that call others through the injected flow client and through their generated executor.</summary>
public class FlowCrumbs(
    IFlowClient flow,
    IFlowCrumbsExecutor executor,
    ICrumbExecutionContextProvider contextProvider)
{
    private static readonly ConcurrencyMeter AloneMeter = new();

    public static int MostRunningAlone => AloneMeter.MostRunning;

    /// <summary>The context keys of this crumb, of one it calls by key and of one it calls through the executor.</summary>
    [Crumb]
    public async Task<string?[]> KeysOfChain()
    {
        return
        [
            contextProvider.ContextKey,
            await flow.ExecuteCrumbAsync<string>(CrumbKeys.FlowCrumbs.OwnKey),
            await executor.OwnKey(),
        ];
    }

    [Crumb]
    public string? OwnKey() => contextProvider.ContextKey;

    /// <summary>Calls <see cref="Alone"/> in both ways at the same time.</summary>
    [Crumb]
    public Task CallAloneInBothWays()
    {
        return Task.WhenAll(Enumerable.Range(0, 10).SelectMany(_ => new[]
        {
            executor.Alone(),
            flow.ExecuteCrumbAsync(CrumbKeys.FlowCrumbs.Alone),
        }));
    }

    [Crumb(IsSingleAndSynchronized = true)]
    public Task Alone() => AloneMeter.PassAsync();
}
