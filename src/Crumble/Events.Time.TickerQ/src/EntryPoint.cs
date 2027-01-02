using Microsoft.Extensions.DependencyInjection;

namespace _42.Crumble;

public static class EntryPoint
{
    /// <summary>
    /// Starts each crumb with a <see cref="TimeEventAttribute"/> when it is due, as a job of TickerQ. The application needs
    /// <c>AddTickerQ()</c>, <c>AddCrumble()</c> and the generated <c>AddCrumbs()</c>, but no schedule of TickerQ.
    /// </summary>
    /// <remarks>
    /// What is due while the application does not run is skipped. After a time in which the process was paused or TickerQ was
    /// stopped, the crumbs of the last ten minutes start. Nothing is shared with other processes, so two instances of an
    /// application both start each crumb.
    /// </remarks>
    /// <param name="this">The services of the application.</param>
    /// <returns>The same services.</returns>
    public static IServiceCollection AddTimeEvents(this IServiceCollection @this) => @this.AddTimeEventsScheduler();
}
