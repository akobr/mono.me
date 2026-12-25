using System.Globalization;
using Shouldly;
using Xunit;

namespace _42.Crumble.Actions.Time.Orleans.UnitTests;

/// <summary>An expression is read in the time zone of its trigger, and the crumb gets the time in UTC.</summary>
public class TimeZoneTests
{
    [Theory]
    [InlineData("Europe/Stockholm", "2026-01-15", "01-15 08:00")]
    [InlineData("Europe/Stockholm", "2026-07-15", "07-15 07:00")]
    [InlineData("America/New_York", "2026-01-15", "01-15 14:00")]
    [InlineData("America/New_York", "2026-07-15", "07-15 13:00")]
    [InlineData("Asia/Kathmandu", "2026-07-15", "07-15 03:15")]
    [InlineData("UTC", "2026-07-15", "07-15 09:00")]
    [InlineData(null, "2026-07-15", "07-15 09:00")]
    public async Task Nine_in_the_morning_is_the_local_time_of_the_zone(string? timeZone, string day, string expected)
    {
        (await StartedOn(day, "0 9 * * *", timeZone)).ShouldBe([expected]);
    }

    /// <summary>On this day 02:00 to 03:00 does not exist in New York.</summary>
    [Theory]
    [InlineData("30 1 * * *", "03-08 06:30")]
    [InlineData("30 2 * * *", "03-08 07:00")]
    [InlineData("30 3 * * *", "03-08 07:30")]
    public async Task A_time_that_daylight_saving_skips_runs_at_the_change(string cron, string expected)
    {
        (await StartedOn("2026-03-08", cron, "America/New_York")).ShouldBe([expected]);
    }

    /// <summary>On this day 01:00 to 02:00 comes twice in New York.</summary>
    [Theory]
    [InlineData("30 1 * * *", "11-01 05:30")]
    [InlineData("30 2 * * *", "11-01 07:30")]
    [InlineData("*/30 1 * * *", "11-01 05:00", "11-01 05:30", "11-01 06:00", "11-01 06:30")]
    public async Task A_time_that_comes_twice_runs_once_unless_it_is_an_interval(string cron, params string[] expected)
    {
        (await StartedOn("2026-11-01", cron, "America/New_York")).ShouldBe(expected);
    }

    [Theory]
    [InlineData("Europe/Stockholm")]
    [InlineData(null)]
    public async Task The_crumb_gets_a_time_that_is_marked_as_utc(string? timeZone)
    {
        var scheduler = new TestScheduler(new TimeActionAttribute("*/5 * * * *") { TimeZone = timeZone });

        await scheduler.TickAsync("2026-12-24 12:00:01");

        scheduler.Occurrences.ShouldBe([TestScheduler.Utc("2026-12-24 11:55"), TestScheduler.Utc("2026-12-24 12:00")]);
        scheduler.Occurrences.ShouldAllBe(static occurrence => occurrence.Kind == DateTimeKind.Utc);
    }

    /// <summary>The occurrences of one UTC day, with all its ticks.</summary>
    private static async Task<IEnumerable<string>> StartedOn(string day, string cron, string? timeZone)
    {
        var scheduler = new TestScheduler(new TimeActionAttribute(cron) { TimeZone = timeZone });
        var midnight = TestScheduler.Utc(day);

        for (var tick = midnight.AddMinutes(10); tick <= midnight.AddDays(1); tick = tick.AddMinutes(10))
        {
            await scheduler.TickAsync(tick.ToString("yyyy-MM-dd HH:mm:01", CultureInfo.InvariantCulture));
        }

        return scheduler.Started;
    }
}
