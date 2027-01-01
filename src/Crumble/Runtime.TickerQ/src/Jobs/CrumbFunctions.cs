using Microsoft.Extensions.DependencyInjection;
using TickerQ.Utilities;
using TickerQ.Utilities.Base;
using TickerQ.Utilities.Enums;

namespace _42.Crumble;

/// <summary>
/// The crumbs as functions of TickerQ, one for each, named by its key. TickerQ has one table of functions for the process, so
/// all of them have the same delegate, which finds its host by the services of the job.
/// </summary>
internal static class CrumbFunctions
{
    /// <exception cref="InvalidOperationException">A key is the name of a function that is not a crumb.</exception>
    public static void Register(IEnumerable<string> crumbKeys)
    {
        var keys = crumbKeys.ToList();

        // no schedule, and no limit of how many run at once
        TickerFunctionProvider.RegisterFunctions(keys.ToDictionary(
            static key => key,
            static _ => (string.Empty, TickerTaskPriority.Normal, (TickerFunctionDelegate)RunJob, 0),
            StringComparer.Ordinal));
        TickerFunctionProvider.Build();

        // TickerQ keeps the first function of a name, and does not say so
        if (keys.Find(static key => TickerFunctionProvider.TickerFunctions[key].Delegate != RunJob) is { } taken)
        {
            throw new InvalidOperationException($"The crumb '{taken}' has the name of a function of TickerQ. Give the crumb another key in its [Crumb], or rename the function.");
        }
    }

    private static Task RunJob(CancellationToken cancellationToken, IServiceProvider services, TickerFunctionContext job)
    {
        var runner = services.GetRequiredService<TickerQCrumbRunner>();

        // A worker of TickerQ keeps the execution context of the call that has started it, for all the jobs that it runs.
        // A crumb must see neither the running context nor the trace of a call that is not its own.
        using var clean = ExecutionContext.SuppressFlow();
        return Task.Run(() => runner.RunAsync(job.FunctionName, job.Id), CancellationToken.None);
    }
}
