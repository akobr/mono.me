using System.Diagnostics;
using System.Globalization;
using Cronos;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Orleans.Reminders;
using Orleans.Storage;
using Orleans.Timers;

namespace _42.Crumble;

[GenerateSerializer]
public record SchedulerState(
    [property: Id(0)] DateTime? LastSchedulingAt);

/// <summary>
/// Starts the crumbs of the time events. At each tick of its reminder it starts what was due since the last tick, and
/// does not wait for the crumbs. After an outage of the cluster it goes on with the last interval.
/// </summary>
public class TimeEventsSchedulerGrain(
    IEventRegistry registry,
    IReminderRegistry reminders,
    [PersistentState("scheduling")] IPersistentState<SchedulerState> persistence,
    IGrainContext context,
    IGrainFactory grains,
    IServiceProvider serviceProvider,
    IOptionsMonitor<TimeEventsSettings> settings,
    [FromKeyedServices(ReminderTimeProviderNames.Reminders)] TimeProvider clock,
    ILogger<TimeEventsSchedulerGrain> logger)
    : IGrainBase, ITimeEventsSchedulerGrain, IRemindable
{
    private const string ReminderName = "TimeEventsScheduling";

    /// <summary>
    /// How long after a full interval the reminder ticks. The clocks of two silos differ a little, and a tick just before
    /// the full interval would leave what is due then to the next one.
    /// </summary>
    private static readonly TimeSpan TickOffset = TimeSpan.FromSeconds(1);

    /// <summary>
    /// How long a silo can need from its start until it is active. After a crash of all silos it is some twenty seconds,
    /// because the new one first has to find out that the others are gone.
    /// </summary>
    private static readonly TimeSpan JoinTime = TimeSpan.FromMinutes(1);

    public IGrainContext GrainContext { get; } = context;

    /// <remarks>It changes nothing, because it can run in the middle of a tick or of <see cref="StartScheduling"/>.</remarks>
    public async Task<bool> IsScheduling()
    {
        return persistence.State.LastSchedulingAt is not null && await HasReminderAsync();
    }

    public async Task StartScheduling()
    {
        // before the reminder, so that a start that fails halfway does not run what was due before the first start
        if (persistence.State.LastSchedulingAt is null)
        {
            persistence.State = new SchedulerState(clock.GetUtcNow().UtcDateTime);

            try
            {
                await persistence.WriteStateAsync();
            }
            catch (InconsistentStateException)
            {
                // silos that start at the same time can have a scheduler each for a moment, and the other one was first
                await persistence.ReadStateAsync();
            }
        }

        // registering it again would move the next tick, and each silo that starts comes here
        if (!await HasReminderAsync())
        {
            await RegisterReminderAsync();
        }
    }

    public async Task ReceiveReminder(string reminderName, TickStatus status)
    {
        var tick = GetPlannedTime(status);
        var start = await GetStartOfTickAsync(tick, status.Period);

        if (start >= tick)
        {
            // another silo has already sent this tick
            return;
        }

        persistence.State = new SchedulerState(tick);
        await StartCrumbsAsync(start, tick);
        await WriteLastTickAsync(tick);

        if (status.Period != settings.CurrentValue.SchedulingInterval)
        {
            await RegisterReminderAsync();
        }
    }

    /// <summary>
    /// The crumbs of the tick have started. If the storage kept an older tick, they would start again once the scheduler
    /// moves to another silo, so a write that fails is tried once more.
    /// </summary>
    private async Task WriteLastTickAsync(DateTime tick)
    {
        try
        {
            await persistence.WriteStateAsync();
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Unable to write the last tick of the time events, trying it once more.");

            // the write can have succeeded without an answer, and the next one needs the version of what is stored
            await persistence.ReadStateAsync();

            if (persistence.State.LastSchedulingAt is not { } stored || stored < tick)
            {
                persistence.State = new SchedulerState(tick);
                await persistence.WriteStateAsync();
            }
        }
    }

    /// <summary>
    /// When the tick should have come. It is a whole second, because the reminder can be a few milliseconds off after it
    /// was registered again.
    /// </summary>
    private static DateTime GetPlannedTime(TickStatus status)
    {
        var sinceFirst = status.CurrentTickTime - status.FirstTickTime;
        var planned = status.CurrentTickTime.AddTicks(-(sinceFirst.Ticks % status.Period.Ticks));

        return new DateTime(planned.Ticks - (planned.Ticks % TimeSpan.TicksPerSecond), DateTimeKind.Utc);
    }

    /// <summary>
    /// The time since which a tick starts the crumbs: usually the last tick. What was due during an outage of the cluster
    /// is skipped, while one tick that was lost although the cluster was up is made up for.
    /// </summary>
    private async Task<DateTime> GetStartOfTickAsync(DateTime tick, TimeSpan period)
    {
        var previousTick = tick - period;

        if (persistence.State.LastSchedulingAt is not { } lastSchedulingAt)
        {
            return previousTick;
        }

        // Cronos refuses a time that is not marked as UTC, and a storage may lose the mark
        var last = DateTime.SpecifyKind(lastSchedulingAt, DateTimeKind.Utc);

        if (last > tick + period)
        {
            logger.LogWarning("The last tick of the time events was at {LastTick:u}, which is after the one of {Tick:u}. A clock was wrong.", last, tick);
            return previousTick;
        }

        if (last >= previousTick)
        {
            return last;
        }

        var limit = await WasClusterUpAsync(previousTick) ? previousTick - period : previousTick;

        if (last >= limit)
        {
            return last;
        }

        logger.LogWarning("Time events that were due after {LastTick:u} and not after {Start:u} are skipped, because the scheduler did not tick.", last, limit);
        return limit;
    }

    /// <summary>Whether a silo that is active now was already active at <paramref name="time"/>.</summary>
    private async Task<bool> WasClusterUpAsync(DateTime time)
    {
        try
        {
            var silos = await grains.GetGrain<IManagementGrain>(0).GetDetailedHosts(onlyActive: true);
            return silos.Any(silo => silo.StartTime <= time - JoinTime);
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Unable to find out since when the cluster is up.");
            return false;
        }
    }

    private Task StartCrumbsAsync(DateTime start, DateTime end)
    {
        var events = registry.GetEvents<TimeEventAttribute, DateTime>();
        return Task.WhenAll(events.Select(model => StartOccurrencesAsync(model, start, end)));
    }

    private async Task StartOccurrencesAsync(EventModel<TimeEventAttribute, DateTime> model, DateTime start, DateTime end)
    {
        foreach (var occurrence in GetOccurrences(model, start, end))
        {
            await StartCrumbAsync(model, occurrence);
        }
    }

    private IEnumerable<DateTime> GetOccurrences(EventModel<TimeEventAttribute, DateTime> model, DateTime start, DateTime end)
    {
        var timeZoneId = model.Event.TimeZone ?? "UTC";

        if (!TimeZoneInfo.TryFindSystemTimeZoneById(timeZoneId, out var timeZone))
        {
            logger.LogWarning("Unable to find time zone '{TimeZoneId}' for crumb of key '{CrumbKey}'.", timeZoneId, model.CrumbKey);
            return [];
        }

        if (!CronExpression.TryParse(model.Event.Cron, CronFormat.Standard, out var cron))
        {
            logger.LogWarning("Unable to parse cron expression '{Cron}' for crumb of key '{CrumbKey}'.", model.Event.Cron, model.CrumbKey);
            return [];
        }

        return cron.GetOccurrences(start, end, timeZone, fromInclusive: false, toInclusive: true);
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
                await model.Executor(serviceProvider, occurrenceUtc);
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

    private async Task<bool> HasReminderAsync()
    {
        return await reminders.GetReminder(GrainContext.GrainId, ReminderName) is not null;
    }

    /// <summary>The first tick comes at the next full interval, so that a crumb that is due then starts at once.</summary>
    private Task RegisterReminderAsync()
    {
        var interval = settings.CurrentValue.SchedulingInterval;
        var sinceTick = TimeSpan.FromTicks((clock.GetUtcNow() - TickOffset).UtcTicks % interval.Ticks);

        return reminders.RegisterOrUpdateReminder(GrainContext.GrainId, ReminderName, interval - sinceTick, interval);
    }
}
