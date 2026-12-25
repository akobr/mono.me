namespace _42.Crumble;

public class TimeActionsSettings
{
    /// <summary>
    /// The time between two ticks of the scheduler. Each tick starts the crumbs that were due since the one before, so
    /// this is how late a crumb can start. Orleans takes no interval below <c>ReminderOptions.MinimumReminderPeriod</c>,
    /// which is one minute by default.
    /// </summary>
    public TimeSpan SchedulingInterval { get; set; } = TimeSpan.FromMinutes(10);
}
