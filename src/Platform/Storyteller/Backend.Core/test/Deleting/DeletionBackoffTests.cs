using _42.Platform.Storyteller.Deleting;

namespace _42.Platform.Storyteller.Backend.Core.UnitTests.Deleting;

// A failed purge is tried again after 1, 5, 15 and 60 minutes, then every 6 hours, by its failures in a row.
public class DeletionBackoffTests
{
    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 5)]
    [InlineData(3, 15)]
    [InlineData(4, 60)]
    [InlineData(5, 360)]
    [InlineData(6, 360)]
    [InlineData(100, 360)]
    [InlineData(int.MaxValue, 360)]
    public void DelayAfter_FollowsTheSchedule(int failures, int minutes)
    {
        DeletionBackoff.DelayAfter(failures).ShouldBe(TimeSpan.FromMinutes(minutes));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void DelayAfter_NoFailureYet_CountsAsTheFirst(int failures)
    {
        DeletionBackoff.DelayAfter(failures).ShouldBe(TimeSpan.FromMinutes(1));
    }

    [Fact]
    public void NextAttemptAt_AddsTheDelayToNow()
    {
        var now = new DateTimeOffset(2026, 12, 6, 10, 0, 0, TimeSpan.Zero);

        DeletionBackoff.NextAttemptAt(now, 3).ShouldBe(now.AddMinutes(15));
        DeletionBackoff.NextAttemptAt(now, 9).ShouldBe(now.AddHours(6));
    }

    [Fact]
    public void Timing_KeepsTheNameLongerThanEveryCacheOfIt()
    {
        DeletionTiming.NameRelease.ShouldBeGreaterThan(TimeSpan.FromMinutes(5), "client and shared certificates are cached for 5 minutes");
        DeletionTiming.NameRelease.ShouldBeGreaterThan(DeletionTiming.PreviewCacheDuration);
        DeletionTiming.SettlingTime.ShouldBeGreaterThan(DeletionTiming.StateCacheDuration);
        DeletionTiming.Lease.ShouldBeGreaterThan(DeletionTiming.Slice);
        DeletionTiming.NameReleaseSeconds.ShouldBe(360);
        DeletionTiming.ReceiptTimeToLiveSeconds.ShouldBe(14 * 24 * 60 * 60);
    }

    [Fact]
    public void EarliestAttemptAt_NeverBeforeTheSettlingTime()
    {
        var deletedAt = new DateTimeOffset(2026, 12, 6, 10, 0, 0, TimeSpan.Zero);

        DeletionTiming.EarliestAttemptAt(deletedAt, deletedAt).ShouldBe(deletedAt.AddMinutes(2), "a restore window of 0 days waits the settling time");
        DeletionTiming.EarliestAttemptAt(deletedAt, deletedAt.AddMinutes(1)).ShouldBe(deletedAt.AddMinutes(2));
        DeletionTiming.EarliestAttemptAt(deletedAt, deletedAt.AddDays(14)).ShouldBe(deletedAt.AddDays(14));
    }
}
