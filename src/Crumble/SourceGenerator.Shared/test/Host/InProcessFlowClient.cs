namespace _42.Crumble.InProcess;

/// <summary>Calls the crumbs of this process. The generated executors call them by it too, with their own context provider.</summary>
public sealed class InProcessFlowClient(InProcessCrumbRunner runner, ICrumbExecutionContextProvider? contextProvider) : IFlowClient
{
    public Task ExecuteCrumbAsync(string crumbKey)
    {
        return Execute(runner.Find(crumbKey, null, null), null);
    }

    public Task ExecuteCrumbAsync<TInput>(string crumbKey, TInput input)
    {
        return Execute(runner.Find(crumbKey, typeof(TInput), null), input);
    }

    public async Task<TOutput> ExecuteCrumbAsync<TOutput>(string crumbKey)
    {
        return (TOutput)(await Execute(runner.Find(crumbKey, null, typeof(TOutput)), null))!;
    }

    public async Task<TOutput> ExecuteCrumbAsync<TInput, TOutput>(string crumbKey, TInput input)
    {
        return (TOutput)(await Execute(runner.Find(crumbKey, typeof(TInput), typeof(TOutput)), input))!;
    }

    public Task<string> StartCrumbAsync(string crumbKey)
    {
        return Start(runner.Find(crumbKey, null, null), null);
    }

    public Task<string> StartCrumbAsync<TInput>(string crumbKey, TInput input)
    {
        return Start(runner.Find(crumbKey, typeof(TInput), null), input);
    }

    private Task<object?> Execute(InProcessCrumb crumb, object? input)
    {
        return runner.Run(crumb, input, contextProvider, Guid.CreateVersion7());
    }

    private Task<string> Start(InProcessCrumb crumb, object? input)
    {
        var executionId = Guid.CreateVersion7();

        // nobody waits for it, and its executor logs a failure
        _ = runner.Run(crumb, input, contextProvider, executionId);
        return Task.FromResult(executionId.ToString("D"));
    }
}
