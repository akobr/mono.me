namespace _42.Crumble;

/// <summary>
/// Calls crumbs of this process by their key, each time by a job of TickerQ. The call runs under the context key of the caller,
/// as a call through a generated executor does, which uses this client too.
/// </summary>
/// <param name="runner">Runs the crumbs.</param>
/// <param name="contextProvider">Gives the context key of the caller. <see langword="null"/> means <c>"default"</c>.</param>
public sealed class TickerQFlowClient(
    TickerQCrumbRunner runner,
    ICrumbExecutionContextProvider? contextProvider = null) : IFlowClient
{
    public Task ExecuteCrumbAsync(string crumbKey)
    {
        return runner.ExecuteAsync(crumbKey, null, null, null, contextProvider);
    }

    public Task ExecuteCrumbAsync<TInput>(string crumbKey, TInput input)
    {
        return runner.ExecuteAsync(crumbKey, typeof(TInput), null, input, contextProvider);
    }

    public async Task<TOutput> ExecuteCrumbAsync<TOutput>(string crumbKey)
    {
        return (TOutput)(await runner.ExecuteAsync(crumbKey, null, typeof(TOutput), null, contextProvider))!;
    }

    public async Task<TOutput> ExecuteCrumbAsync<TInput, TOutput>(string crumbKey, TInput input)
    {
        return (TOutput)(await runner.ExecuteAsync(crumbKey, typeof(TInput), typeof(TOutput), input, contextProvider))!;
    }

    public Task<string> StartCrumbAsync(string crumbKey)
    {
        return runner.StartAsync(crumbKey, null, null, contextProvider);
    }

    public Task<string> StartCrumbAsync<TInput>(string crumbKey, TInput input)
    {
        return runner.StartAsync(crumbKey, typeof(TInput), input, contextProvider);
    }
}
