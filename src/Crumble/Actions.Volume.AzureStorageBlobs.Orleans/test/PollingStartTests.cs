using Moq;
using Orleans.Runtime;
using Orleans.Storage;
using Shouldly;
using Xunit;
using static _42.Crumble.Actions.Volume.AzureStorageBlobs.Orleans.UnitTests.TestPolling;

namespace _42.Crumble.Actions.Volume.AzureStorageBlobs.Orleans.UnitTests;

/// <summary>What happens when a silo starts the polling, and what a tick does with the reminder.</summary>
public class PollingStartTests
{
    private const string Registration = "register VolumePooling 00:10:00 00:10:00";

    /// <summary>The state is first: a start that fails halfway must not take older entities for new ones.</summary>
    [Fact]
    public async Task The_first_start_stores_the_time_and_registers_the_reminder()
    {
        var polling = new TestPolling(On(null));
        polling.Pass(TimeSpan.FromMilliseconds(1_999));

        (await polling.IsPoolingAsync()).ShouldBeFalse();
        await polling.StartAsync();

        polling.Calls.ShouldBe(["write", Registration]);
        polling.Stored.ShouldBe(new VolumeActionPoolingState(new FakeStart().Time.AddSeconds(1)));
        (await polling.IsPoolingAsync()).ShouldBeTrue();
    }

    [Fact]
    public async Task A_silo_that_starts_later_changes_nothing()
    {
        var polling = new TestPolling(On(null));
        await polling.StartAsync();
        var stored = polling.Stored;
        polling.Calls.Clear();
        polling.Pass(TimeSpan.FromMinutes(3));

        polling.Restart(On(null));
        await polling.StartAsync();

        polling.Calls.ShouldBeEmpty();
        polling.Stored.ShouldBe(stored);
    }

    [Fact]
    public async Task A_reminder_that_is_gone_is_registered_again_and_the_state_stays()
    {
        var polling = new TestPolling(On(null));
        await polling.StartAsync();
        polling.Volume.Put("a");
        polling.Calls.Clear();
        polling.Reminders.Setup(static it => it.GetReminder(It.IsAny<GrainId>(), It.IsAny<string>())).ReturnsAsync((IGrainReminder)null!);

        (await polling.IsPoolingAsync()).ShouldBeFalse();
        await polling.StartAsync();
        polling.Calls.ShouldBe([Registration]);
        await polling.PassAndSweepAsync();

        polling.Started.ShouldBe(["crumb a"]);
    }

    [Fact]
    public async Task A_start_that_another_activation_was_first_with_takes_its_state()
    {
        var polling = new TestPolling(On(null));
        var other = new VolumeActionPoolingState(polling.Clock.GetUtcNow().AddMinutes(-1));
        polling.OnWrite = () =>
        {
            polling.Stored = other;
            polling.OnWrite = static () => Task.CompletedTask;
            throw new InconsistentStateException("other");
        };

        await polling.StartAsync();

        polling.Calls.ShouldBe(["write", "read", Registration]);
        await polling.SweepAsync();
        polling.Calls.ShouldBe(["write", "read", Registration, "write"]);
    }

    [Fact]
    public async Task A_start_that_cannot_store_its_time_fails()
    {
        var polling = new TestPolling(On(null)) { OnWrite = static () => throw new InvalidOperationException("storage") };

        await Should.ThrowAsync<InvalidOperationException>(polling.StartAsync());

        polling.Calls.ShouldBe(["write"]);
    }

    [Fact]
    public async Task A_changed_interval_counts_from_the_next_tick()
    {
        var polling = new TestPolling(On(null));
        await polling.StartAsync();
        polling.Calls.Clear();

        await polling.TickAsync(TimeSpan.FromMinutes(10));
        polling.Calls.ShouldBeEmpty();
        polling.Settings.PoolingInterval = TimeSpan.FromMinutes(2);
        await polling.TickAsync(TimeSpan.FromMinutes(10));

        polling.Calls.ShouldBe(["register VolumePooling 00:02:00 00:02:00"]);
    }

    /// <summary>A silo of the old version can get the grain during an update. The reminder must outlive it.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_silo_that_does_not_know_the_volume_leaves_it_to_the_others(bool hasClient)
    {
        var polling = new TestPolling(On(null));
        await polling.StartAsync();
        polling.Volume.Put("a");
        polling.Calls.Clear();

        polling.Restart(hasClient ? polling.Volume.Client : null, hasClient ? [] : [On(null)]);
        await polling.PassAndSweepAsync();
        polling.Log.Entries.ShouldHaveSingleItem().ShouldStartWith("Warning: The volume 'documents' is not polled");
        polling.Calls.ShouldBeEmpty();
        polling.Reminders.Verify(static it => it.UnregisterReminder(It.IsAny<GrainId>(), It.IsAny<IGrainReminder>()), Times.Never);

        polling.Restart(On(null));
        await polling.PassAndSweepAsync();
        polling.Started.ShouldBe(["crumb a"]);
    }

    private sealed class FakeStart
    {
        public DateTimeOffset Time { get; } = new Microsoft.Extensions.Time.Testing.FakeTimeProvider().GetUtcNow();
    }
}
