using Microsoft.Extensions.DependencyInjection;

namespace _42.Crumble;

public static class EntryPoint
{
    /// <summary>
    /// Runs the crumbs with a <see cref="MessageEventAttribute"/> for the messages of their Azure Storage queues, each crumb as a
    /// job of TickerQ. The application polls the queues from its start until it stops, and receives nothing while TickerQ is
    /// stopped.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The application also needs <c>AddTickerQ()</c>, <c>AddCrumble()</c> and the generated <c>AddCrumbs()</c>, and a
    /// <c>QueueServiceClient</c> in its services. The queues must exist, only a missing poison queue is created.
    /// </para>
    /// <para>
    /// Make <see cref="MessagePoolingSettings.VisibilityTimeout"/> longer than the longest crumb. One that takes longer goes on,
    /// but counts as failed, and its message comes again. Which crumbs are left for a message is kept in memory, so after a
    /// restart all of them run again.
    /// </para>
    /// </remarks>
    public static IServiceCollection AddMessageEvents(this IServiceCollection @this, Action<MessagePoolingSettings>? configure = null)
    {
        return @this.AddMessageEventsOfOneProcess(configure);
    }
}
