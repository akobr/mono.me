using Orleans;
using Orleans.Concurrency;

namespace _42.Crumble;

/// <inheritdoc cref="ICrumbLauncherGrain"/>
[StatelessWorker]
public class CrumbLauncherGrain : Grain, ICrumbLauncherGrain
{
    public Task Launch(ICrumbGrain crumb, Guid executionId)
    {
        return crumb.StartCrumb(executionId);
    }

    public Task Launch<TInput>(ICrumbGrain<TInput> crumb, TInput input, Guid executionId)
    {
        return crumb.StartCrumb(input, executionId);
    }
}
