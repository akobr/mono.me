using System.Diagnostics;
using System.Globalization;
using Microsoft.Extensions.Logging;

namespace _42.Crumble;

/// <summary>Starts the crumbs of the time events. Its host decides when, and for which span of time.</summary>
/// <param name="execute">Calls the executor of an event for one due time, with the services that the host has for it.</param>
/// <param name="logger">The log of the host.</param>
internal sealed class TimeEventStarter(Func<EventModel<TimeEventAttribute, DateTime>, DateTime, Task> execute, ILogger logger)
{
    /// <summary>
    /// Starts what is due after <paramref name="start"/> and not after <paramref name="end"/>, the occurrences of one event in
    /// their order and the events at the same time. A start that fails is logged.
    /// </summary>
    /// <returns>A task that completes when all crumbs have been started. It does not wait for their end.</returns>
    public Task StartCrumbsAsync(IEnumerable<TimeEventSchedule> schedules, DateTime start, DateTime end)
    {
        return Task.WhenAll(schedules.Select(schedule => StartOccurrencesAsync(schedule, start, end)));
    }

    private async Task StartOccurrencesAsync(TimeEventSchedule schedule, DateTime start, DateTime end)
    {
        foreach (var occurrence in schedule.GetOccurrences(start, end))
        {
            await StartCrumbAsync(schedule.Model, occurrence);
        }
    }

    private async Task StartCrumbAsync(EventModel<TimeEventAttribute, DateTime> model, DateTime occurrenceUtc)
    {
        using var activity = Telemetry.ActivitySource.StartActivity("crumble.event", ActivityKind.Producer);

        if (activity is not null)
        {
            activity.AddTag("eventType", EventKeys.Time);
            activity.AddTag("eventTimeUtc", occurrenceUtc);
        }

        string outcome;

        try
        {
            // many events are due at a full hour, so the time alone does not say which one it was
            var context = new CrumbExecutionContext();
            context.SetEvent(EventKeys.Time, model.CrumbKey, occurrenceUtc.ToString("O", CultureInfo.InvariantCulture));

            using (RunningCrumbContext.Enter(context))
            {
                await execute(model, occurrenceUtc);
            }

            outcome = "success";
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Unable to start crumb of key '{CrumbKey}' that is due at {Occurrence:u}.", model.CrumbKey, occurrenceUtc);
            activity?.SetStatus(ActivityStatusCode.Error, exception.Message);
            outcome = "failure";
        }

        Telemetry.Events.Add(
            1,
            new KeyValuePair<string, object?>("outcome", outcome),
            new KeyValuePair<string, object?>("eventType", EventKeys.Time));
    }
}
