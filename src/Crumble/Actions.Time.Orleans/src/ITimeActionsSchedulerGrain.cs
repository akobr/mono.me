using Orleans;

namespace _42.Crumble;

public interface ITimeActionsSchedulerGrain : IGrainWithStringKey
{
    /// <summary>Makes sure that the scheduler ticks. A scheduler that already does goes on as before.</summary>
    /// <returns>A task that completes when the reminder of the scheduler is registered.</returns>
    Task StartScheduling();
}
