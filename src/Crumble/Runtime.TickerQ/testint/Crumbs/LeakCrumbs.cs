using System.Diagnostics;

namespace _42.Crumble.Runtime.TickerQ.IntegrationTests;

/// <summary>Crumbs that look at what flows with the execution context.</summary>
public class LeakCrumbs(ILeakCrumbsExecutor executor)
{
    public static readonly AsyncLocal<string?> Flowing = new();

    [Crumb]
    public string? GetFlowing() => Flowing.Value;

    [Crumb]
    public string? GetTrace() => Activity.Current?.TraceId.ToString();

    [Crumb]
    public Task<string?> CallGetTrace() => executor.GetTrace();
}
