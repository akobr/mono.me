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

    private Task StartAsync()
    {
        return factory.GetGrain<ITimeActionsSchedulerGrain>("default").StartScheduling();
    }
}
