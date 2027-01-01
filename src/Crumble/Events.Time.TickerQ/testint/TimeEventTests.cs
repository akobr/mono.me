using System.Text;
using _42.Crumble.Testing;
using Shouldly;
using TickerQ.Utilities.Entities;
using TickerQ.Utilities.Enums;
using TickerQ.Utilities.Interfaces;
using Xunit;

namespace _42.Crumble.Events.Time.TickerQ.IntegrationTests;

/// <summary>Crumbs run from their schedule in an application that is set up with nothing but <c>AddTimeEvents()</c>.</summary>
public class TimeEventTests
{
    [Fact]
    public async Task A_crumb_runs_as_a_job_when_it_is_due()
    {
        await using var application = await Application.StartAsync("2026-12-24 11:59:40");
        application.Runs.More.ShouldBe(0);

        await application.Clock.PassPauseAsync();
        var (due, context) = await application.Runs.NextAsync();

        application.Clock.Now.ShouldBe(TestClock.Utc("2026-12-24 12:00:00"));
        due.ShouldBe(TestClock.Utc("2026-12-24 12:00:00"));
        due.Kind.ShouldBe(DateTimeKind.Utc);
        var job = await FindJobAsync(application, context.Id);
        job.ShouldNotBeNull().Function.ShouldBe(CrumbKeys.TimedCrumbs.EveryMinute);
        Encoding.UTF8.GetString(job.Request).ShouldContain("\"input\":\"2026-12-24T12:00:00Z\"");

        application.Runs.Open();
        await application.StopAsync();
        (await FindJobAsync(application, context.Id)).ShouldBeNull();
        application.Runs.More.ShouldBe(0);
    }

    [Fact]
    public async Task A_crumb_gets_the_event_that_started_it_with_its_context()
    {
        await using var application = await Application.StartAsync("2026-12-24 11:59:40");

        await application.Clock.PassPauseAsync();
        var (_, context) = await application.Runs.NextAsync();

        context.ContextKey.ShouldBe(CrumbExecutionContext.DefaultContextKey);
        context.Flags.ShouldBeEmpty();
        context.Properties.ShouldBe(
            new Dictionary<string, object>
            {
                [EventKeys.TypePropertyName] = EventKeys.Time,
                [EventKeys.IdPropertyName] = $"{CrumbKeys.TimedCrumbs.EveryMinute}/2026-12-24T12:00:00.0000000Z",
            },
            ignoreOrder: true);
    }

    /// <summary>On this day the clocks go from 02:00 to 03:00, which is 07:00 UTC. TickerQ has one time zone for all its schedules.</summary>
    [Fact]
    public async Task A_crumb_runs_in_the_time_zone_of_its_event()
    {
        await using var application = await Application.StartAsync("2026-03-08 06:59:40");

        await application.Clock.PassPauseAsync();
        var runs = new[] { await application.Runs.NextAsync(), await application.Runs.NextAsync() };

        runs.Select(static run => run.Context.Properties[EventKeys.IdPropertyName]).ShouldBe(
            [$"{CrumbKeys.TimedCrumbs.EveryMinute}/2026-03-08T07:00:00.0000000Z", $"{CrumbKeys.TimedCrumbs.NightlyInNewYork}/2026-03-08T07:00:00.0000000Z"],
            ignoreOrder: true);
    }

    [Fact]
    public async Task The_stop_of_the_application_ends_the_schedule()
    {
        await using var application = await Application.StartAsync("2026-12-24 11:59:40");

        await application.StopAsync().WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        application.Clock.Advance(TimeSpan.FromMinutes(5));

        application.Runs.More.ShouldBe(0);
    }

    [Fact]
    public async Task While_TickerQ_is_stopped_nothing_starts_and_the_last_minutes_are_made_up_for()
    {
        await using var application = await Application.StartAsync("2026-12-24 11:57:40", TickerQStartMode.Manual);
        application.Runs.Open();

        await application.Clock.RunUntilAsync("2026-12-24 12:00:15");
        application.Runs.More.ShouldBe(0);

        await application.Get<ITickerQHostScheduler>().StartAsync(TestContext.Current.CancellationToken);
        await application.Clock.PassPauseAsync();
        var runs = new[] { await application.Runs.NextAsync(), await application.Runs.NextAsync(), await application.Runs.NextAsync() };

        // the crumbs run at the same time
        runs.Select(static run => run.Due).Order().ShouldBe(
            [TestClock.Utc("2026-12-24 11:58"), TestClock.Utc("2026-12-24 11:59"), TestClock.Utc("2026-12-24 12:00")]);
        await application.StopAsync();
        application.Runs.More.ShouldBe(0);
    }

    private static Task<TimeTickerEntity?> FindJobAsync(Application application, Guid id)
    {
        return application.Get<ITickerPersistenceProvider<TimeTickerEntity, CronTickerEntity>>().GetTimeTickerById(id, CancellationToken.None)!;
    }
}
