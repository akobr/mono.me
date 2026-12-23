using System.Collections.Concurrent;

namespace _42.Crumble.Runtime.Orleans.IntegrationTests;

/// <summary>
/// Crumbs that nobody waits for. Each tells what it saw in <see cref="RunOf"/>, which a test awaits: the silos of the
/// test cluster run in this process.
/// </summary>
public class StartedCrumbs(IFlowClient flow, ICrumbExecutionContextProvider contextProvider)
{
    private static readonly ConcurrentDictionary<string, TaskCompletionSource<StartedRun>> Runs = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, TaskCompletionSource> Gates = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, TaskCompletionSource> Arrivals = new(StringComparer.Ordinal);

    /// <summary>Waits until the crumb with this execution id has run.</summary>
    public static Task<StartedRun> RunOf(string executionId) => GetRun(executionId).Task.WaitAsync(Rendezvous.Timeout);

    /// <summary>Waits until a crumb waits at <paramref name="gate"/>.</summary>
    public static Task ArrivalAt(string gate) => GetSignal(Arrivals, gate).Task.WaitAsync(Rendezvous.Timeout);

    /// <summary>Lets the crumbs that wait at <paramref name="gate"/> go on.</summary>
    public static void Open(string gate) => GetSignal(Gates, gate).TrySetResult();

    [Crumb]
    public void Report() => Complete();

    [Crumb]
    public string ReportWithOutput(string input)
    {
        Complete(input);
        return input;
    }

    [Crumb]
    public async Task ReportBehind(string gate)
    {
        await PassAsync(gate);
        Complete(gate);
    }

    [Crumb(IsSingleAndSynchronized = true)]
    public async Task ReportAloneBehind(string gate)
    {
        await PassAsync(gate);
        Complete(gate);
    }

    [Crumb]
    public Task<string> StartReport(string flag)
    {
        var context = contextProvider.GetExecutionContext();
        context.Flags.Add(flag);
        context.Properties["origin"] = $"set with {flag}";
        return flow.StartCrumbAsync(CrumbKeys.StartedCrumbs.ReportWithOutput, flag);
    }

    /// <summary>Starts itself once: the start must not wait for the activation it runs in.</summary>
    [Crumb(IsSingleAndSynchronized = true)]
    public async Task<string?> StartItself(bool isFirst)
    {
        if (isFirst)
        {
            return await flow.StartCrumbAsync(CrumbKeys.StartedCrumbs.StartItself, false);
        }

        Complete();
        return null;
    }

    [Crumb]
    public void TakeAnything(object input) => Complete(input.ToString());

    [Crumb]
    public void Fail() => throw new InvalidOperationException("This crumb always fails.");

    private static TaskCompletionSource<StartedRun> GetRun(string executionId)
    {
        return Runs.GetOrAdd(executionId, static _ => new(TaskCreationOptions.RunContinuationsAsynchronously));
    }

    private static Task PassAsync(string gate)
    {
        GetSignal(Arrivals, gate).TrySetResult();
        return GetSignal(Gates, gate).Task.WaitAsync(Rendezvous.Timeout);
    }

    private static TaskCompletionSource GetSignal(ConcurrentDictionary<string, TaskCompletionSource> signals, string gate)
    {
        return signals.GetOrAdd(gate, static _ => new(TaskCreationOptions.RunContinuationsAsynchronously));
    }

    private void Complete(string? input = null)
    {
        var context = contextProvider.GetExecutionContext();
        GetRun(context.Id.ToString("D")).TrySetResult(new StartedRun(
            context.ContextKey,
            [.. context.Flags],
            [.. context.Properties.Select(static property => $"{property.Key}={property.Value}")],
            input));
    }
}
