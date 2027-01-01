using Cronos;
using Microsoft.Extensions.Logging;

namespace _42.Crumble;

/// <summary>When a time event is due: its CRON expression, read in its time zone. All times are in UTC.</summary>
internal sealed class TimeEventSchedule(EventModel<TimeEventAttribute, DateTime> model, CronExpression cron, TimeZoneInfo timeZone)
{
    public EventModel<TimeEventAttribute, DateTime> Model { get; } = model;

    /// <summary>
    /// Reads the schedules of all time events, each time it is enumerated. An event with a wrong expression or an unknown time
    /// zone is logged and left out, so that it does not affect the others.
    /// </summary>
    public static IEnumerable<TimeEventSchedule> ReadAll(IEventRegistry registry, ILogger logger)
    {
        foreach (var model in registry.GetEvents<TimeEventAttribute, DateTime>())
        {
            var timeZoneId = model.Event.TimeZone ?? "UTC";

            if (!TimeZoneInfo.TryFindSystemTimeZoneById(timeZoneId, out var timeZone))
            {
                logger.LogWarning("Unable to find time zone '{TimeZoneId}' for crumb of key '{CrumbKey}'.", timeZoneId, model.CrumbKey);
            }
            else if (!CronExpression.TryParse(model.Event.Cron, CronFormat.Standard, out var cron))
            {
                logger.LogWarning("Unable to parse cron expression '{Cron}' for crumb of key '{CrumbKey}'.", model.Event.Cron, model.CrumbKey);
            }
            else
            {
                yield return new TimeEventSchedule(model, cron, timeZone);
            }
        }
    }

    /// <summary>Gives the times after <paramref name="start"/> and not after <paramref name="end"/>, in their order.</summary>
    public IEnumerable<DateTime> GetOccurrences(DateTime start, DateTime end)
    {
        return cron.GetOccurrences(start, end, timeZone, fromInclusive: false, toInclusive: true);
    }

    /// <summary>Gives the first time after <paramref name="start"/>, if there is one.</summary>
    public DateTime? GetNextOccurrence(DateTime start) => cron.GetNextOccurrence(start, timeZone);
}
