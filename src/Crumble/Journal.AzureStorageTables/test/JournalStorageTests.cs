using Shouldly;
using Xunit;

namespace _42.Crumble.Journal.AzureStorageTables.UnitTests;

/// <summary>The day of a run, which is in its id.</summary>
public class JournalStorageTests
{
    [Theory]
    [InlineData("2026-12-27T00:00:00.000Z", "2026-12-27")]
    [InlineData("2026-12-27T23:59:59.999Z", "2026-12-27")]
    [InlineData("2026-12-28T01:00:00.000+02:00", "2026-12-27")]
    public void The_day_is_the_one_of_the_id_in_UTC(string made, string day)
    {
        var id = Guid.CreateVersion7(DateTimeOffset.Parse(made, null));

        JournalStorage.TryGetDay(id, out var found).ShouldBeTrue();

        JournalStorage.GetPartitionKey(found).ShouldBe(day);
    }

    [Theory]
    [InlineData("8f14e45f-ceea-467f-a0e6-0b3c1f5d2a11")]
    [InlineData("ffffffff-ffff-7000-8000-000000000000")] // a day after the last one of .NET
    public void An_id_without_a_day_is_recorded_on_the_day_of_the_start(string id)
    {
        JournalStorage.TryGetDay(Guid.Parse(id), out _).ShouldBeFalse();

        JournalStorage
            .GetDay(Guid.Parse(id), new DateTimeOffset(2026, 12, 28, 1, 0, 0, TimeSpan.FromHours(2)))
            .ShouldBe(new DateOnly(2026, 12, 27));
    }
}
