using Orleans;
using Orleans.Concurrency;

namespace _42.Crumble;

public interface ITimeActionsSchedulerGrain : IGrainWithStringKey
{
    /// <summary>
    /// Whether the scheduler already ticks. It answers during a tick too, while <see cref="StartScheduling"/> waits for the
    /// end of the tick, which can take longer than a call may.
    /// </summary>
    /// <returns><c>false</c> when the scheduler has to be started.</returns>
    [AlwaysInterleave]
    Task<bool> IsScheduling();

    /// <summary>Makes sure that the scheduler ticks. A scheduler that already does goes on as before.</summary>
    /// <returns>A task that completes when the reminder of the scheduler is registered.</returns>
    Task StartScheduling();
}
