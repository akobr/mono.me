using System.Collections.Concurrent;

namespace _42.Crumble.Runtime.TickerQ.IntegrationTests;

/// <summary>Crumbs that run once at a time under one context key, and crumbs that call them.</summary>
public class SynchronizedCrumbs(ISynchronizedCrumbsExecutor executor, IFlowClient flow, WorkLog log)
{
    [Crumb(IsSingleAndSynchronized = true)]
    public Task Work(int number) => log.DoAsync(number);

    [Crumb]
    public Task WorkAtOnce(int number) => log.DoAsync(number);

    [Crumb(IsSingleAndSynchronized = true)]
    public Task CallItself(int depth) => depth == 0 ? Task.CompletedTask : executor.CallItself(depth - 1);

    [Crumb(IsSingleAndSynchronized = true)]
    public async Task StartItself(int depth)
    {
        log.Done.Enqueue(depth);

        if (depth > 0)
        {
            await flow.StartCrumbAsync(CrumbKeys.SynchronizedCrumbs.StartItself, depth - 1);
        }
    }

    /// <summary>Calls <see cref="Right"/>, which calls this one.</summary>
    [Crumb(IsSingleAndSynchronized = true)]
    public async Task Left()
    {
        await log.Meet();
        await executor.PassOn(CrumbKeys.SynchronizedCrumbs.Right);
    }

    [Crumb(IsSingleAndSynchronized = true)]
    public async Task Right()
    {
        await log.Meet();
        await executor.PassOn(CrumbKeys.SynchronizedCrumbs.Left);
    }

    /// <summary>A crumb between the two that wait for each other, which is not synchronised itself.</summary>
    [Crumb]
    public Task PassOn(string crumbKey) => flow.ExecuteCrumbAsync(crumbKey);

    /// <summary>Gives back the list that the next run changes.</summary>
    [Crumb(IsSingleAndSynchronized = true)]
    public List<int> Collect(int number)
    {
        log.Collected.Add(number);
        return log.Collected;
    }

    /// <summary>Makes a call when the stop of the application has begun.</summary>
    [Crumb]
    public async Task WorkDuringTheStop(int number)
    {
        log.Arrived.SetResult();
        await log.Gate.Task;
        await executor.Work(number);
    }

    /// <summary>Many calls of one caller at once, which wait for each other but not for the caller.</summary>
    [Crumb(IsSingleAndSynchronized = true)]
    public Task CallMany() => Task.WhenAll(Enumerable.Range(0, 5).Select(number => executor.Work(number)));
}
