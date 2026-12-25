namespace _42.Crumble;

/// <summary>
/// Starts the scheduler when the silo is active. When that fails, the silo does not start. Orleans finds this in the
/// container, while it ignores an <see cref="IStartupTask"/> there.
/// </summary>
/// <param name="factory">The grain factory of the silo.</param>
public class TimeActionsBootstrap(IGrainFactory factory) : ILifecycleParticipant<ISiloLifecycle>
{
    public void Participate(ISiloLifecycle lifecycle)
    {
        lifecycle.Subscribe<TimeActionsBootstrap>(ServiceLifecycleStage.Active, _ => StartAsync());
    }

    private async Task StartAsync()
    {
        var scheduler = factory.GetGrain<ITimeActionsSchedulerGrain>("default");

        // a silo that joins while a tick is in progress does not wait for its end
        if (!await scheduler.IsScheduling())
        {
            await scheduler.StartScheduling();
        }
    }
}
