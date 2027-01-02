using Moq;
using Orleans.Runtime;
using Orleans.Storage;
using Shouldly;
using Xunit;
using static _42.Crumble.Events.Volume.AzureStorageBlobs.Orleans.UnitTests.TestPolling;

namespace _42.Crumble.Events.Volume.AzureStorageBlobs.Orleans.UnitTests;

/// <summary>What happens when a silo starts the polling, and what a tick does with the reminder.</summary>
public class PollingStartTests
{
    private const string Registration = "register VolumePooling 00:10:00 00:10:00";

    /// <summary>The state is first: a start that fails halfway must not take older entities for new ones.</summary>
    [Fact]
    public async Task The_first_start_stores_the_time_and_registers_the_reminder()
    {
        var polling = new TestPolling(On(null));
        var start = polling.Clock.GetUtcNow();
        polling.Pass(TimeSpan.FromMilliseconds(1_999));

        (await polling.IsPoolingAsync()).ShouldBeFalse();
        await polling.StartAsync();

        polling.Calls.ShouldBe(["write", Registration]);
        polling.Stored.ShouldBe(new VolumeEventPoolingState(start.AddSeconds(1)));
        polling.Log.Entries.ShouldBeEmpty();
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
        polling.HasReminder = false;

        (await polling.IsPoolingAsync()).ShouldBeFalse();
        await polling.StartAsync();
        polling.Calls.ShouldBe([Registration]);
        await polling.PassAndSweepAsync();

        polling.Started.ShouldBe(["crumb a"]);
    }

    /// <summary>The other activation can have registered the reminder at any time, which does not make its state a lost one.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task A_start_that_another_activation_was_first_with_takes_its_state(bool hasReminderBefore, bool hasReminderAfter)
    {
        string[] calls = ["write", "read", .. hasReminderAfter ? [] : new[] { Registration }];
        var polling = new TestPolling(On(null)) { HasReminder = hasReminderBefore };
        var other = new VolumeEventPoolingState(polling.Clock.GetUtcNow().AddMinutes(-1));
        polling.OnWrite = () =>
        {
            polling.Stored = other;
            polling.OnWrite = static () => Task.CompletedTask;
            polling.HasReminder = hasReminderAfter;
            throw new InconsistentStateException("other");
        };

        await polling.StartAsync();

        polling.Calls.ShouldBe(calls);
        polling.Log.Entries.ShouldBeEmpty();
        await polling.SweepAsync();
        polling.Calls.ShouldBe([.. calls, "write"]);
    }

    [Fact]
    public async Task A_start_that_is_first_is_no_lost_state_when_the_second_one_registers_the_reminder()
    {
        var polling = new TestPolling(On(null));
        polling.OnWrite = () =>
        {
            polling.HasReminder = true;
            return Task.CompletedTask;
        };

        await polling.StartAsync();

        polling.Calls.ShouldBe(["write"]);
        polling.Log.Entries.ShouldBeEmpty();
    }

    /// <summary>The same activation gets the next call, for example from another silo. It must not take its time for stored.</summary>
    [Fact]
    public async Task A_start_that_cannot_store_its_time_fails_and_the_next_one_begins_again()
    {
        var polling = new TestPolling(On(null)) { OnWrite = static () => throw new InvalidOperationException("storage") };

        await Should.ThrowAsync<InvalidOperationException>(polling.StartAsync());
        polling.Calls.ShouldBe(["write"]);

        polling.Pass(TimeSpan.FromMinutes(1));
        await Should.ThrowAsync<InvalidOperationException>(polling.StartAsync());
        polling.Calls.ShouldBe(["write", "write"]);

        polling.OnWrite = static () => Task.CompletedTask;
        await polling.StartAsync();
        polling.Calls.ShouldBe(["write", "write", "write", Registration]);
        polling.Stored.ShouldBe(new VolumeEventPoolingState(polling.Clock.GetUtcNow()));
    }

    /// <summary>A storage that has lost its states is often noticed by a silo that starts, and not by a tick.</summary>
    [Fact]
    public async Task A_state_that_is_lost_is_a_first_start_with_a_warning_also_when_a_silo_starts()
    {
        var polling = new TestPolling(On(null));
        await polling.StartAsync();
        polling.Volume.Put("lost");
        polling.Pass(TimeSpan.FromMinutes(5));
        polling.Stored = new VolumeEventPoolingState(null);
        polling.Calls.Clear();

        polling.Restart(On(null));
        await polling.StartAsync();

        polling.Calls.ShouldBe(["write"]);
        polling.Log.Entries.ShouldBe(["Warning: The state of the volume 'documents' is lost. Its crumbs start for the entities from now on."]);
        polling.Volume.Put("new");
        await polling.PassAndSweepAsync();
        polling.Started.ShouldBe(["crumb new"]);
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
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    public async Task A_silo_that_does_not_know_the_volume_leaves_it_to_the_others(bool hasCrumb, bool hasClient, bool isTurnedOn)
    {
        var polling = new TestPolling(On(null));
        await polling.StartAsync();
        polling.Volume.Put("a");
        polling.Calls.Clear();

        polling.Settings.IsTurnedOn = isTurnedOn;
        polling.Restart(hasClient ? polling.Volume.Client : null, hasCrumb ? [On(null)] : []);
        await polling.PassAndSweepAsync();
        polling.Log.Entries.ShouldHaveSingleItem().ShouldStartWith("Warning: The volume 'documents' is not polled");
        polling.Calls.ShouldBeEmpty();
        polling.Reminders.Verify(static it => it.UnregisterReminder(It.IsAny<GrainId>(), It.IsAny<IGrainReminder>()), Times.Never);

        polling.Settings.IsTurnedOn = true;
        polling.Restart(On(null));
        await polling.PassAndSweepAsync();
        polling.Started.ShouldBe(["crumb a"]);
    }

    /// <summary>The reminder stays when a volume moves to another store. The container can still be there, with other files.</summary>
    [Fact]
    public async Task A_volume_that_is_now_in_another_store_is_not_polled()
    {
        var polling = new TestPolling(On(null));
        await polling.StartAsync();
        polling.Volume.Put("a");
        polling.Map = new VolumeMap();
        polling.Map.Add(new VolumeRegistration("documents", "other store"));

        polling.Restart(On(null));
        await polling.PassAndSweepAsync();

        polling.Started.ShouldBeEmpty();
        polling.Reminders.Verify(static it => it.UnregisterReminder(It.IsAny<GrainId>(), It.IsAny<IGrainReminder>()), Times.Never);
        polling.Log.Entries.ShouldBe(["Information: The volume 'documents' is in the other store now, and no longer in the Azure Blob Storage. This polling of the old place does nothing."]);
    }
}
