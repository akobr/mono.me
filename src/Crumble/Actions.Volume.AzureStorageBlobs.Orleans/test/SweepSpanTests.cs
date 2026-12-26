using Shouldly;
using Xunit;
using static _42.Crumble.Actions.Volume.AzureStorageBlobs.Orleans.UnitTests.TestPolling;

namespace _42.Crumble.Actions.Volume.AzureStorageBlobs.Orleans.UnitTests;

/// <summary>Which entities a sweep starts the crumbs for: each new one once, however the sweeps and the uploads overlap.</summary>
public class SweepSpanTests
{
    private static readonly TimeSpan Second = TimeSpan.FromSeconds(1);

    [Fact]
    public async Task A_new_entity_starts_its_crumb_once()
    {
        var polling = await StartAsync(On(null));

        polling.Volume.Put("a.txt");
        await polling.PassAndSweepAsync();
        await polling.PassAndSweepAsync();
        await polling.PassAndSweepAsync();

        polling.Started.ShouldBe(["crumb a.txt"]);
    }

    [Fact]
    public async Task What_was_there_before_the_first_start_is_not_new()
    {
        var polling = new TestPolling(On(null), On(null, "synchronized", synchronized: true));
        polling.Volume.Put("old.txt");
        polling.Pass(Second);

        await polling.StartAsync();
        polling.Volume.Put("new.txt");
        await polling.PassAndSweepAsync();

        polling.Started.ShouldBe(["crumb new.txt", "synchronized new.txt"]);
    }

    /// <summary>The storage has whole seconds. An entity that comes right after the start seems to be older than it.</summary>
    [Fact]
    public async Task An_entity_from_the_second_of_the_first_start_is_new()
    {
        var polling = new TestPolling(On(null));
        polling.Pass(TimeSpan.FromMilliseconds(700));
        await polling.StartAsync();

        polling.Pass(TimeSpan.FromMilliseconds(100));
        polling.Volume.Put("a.txt");
        await polling.PassAndSweepAsync();

        polling.Started.ShouldBe(["crumb a.txt"]);
    }

    [Fact]
    public async Task An_entity_that_is_younger_than_the_settling_time_waits_for_the_next_sweep()
    {
        var polling = await StartAsync(On(null));

        polling.Pass(TimeSpan.FromMinutes(5));
        polling.Volume.Put("old-enough.txt");
        polling.Pass(Second);
        polling.Volume.Put("too-young.txt");
        polling.Pass(polling.Settings.SettlingTime);
        await polling.SweepAsync();
        polling.Started.ShouldBe(["crumb old-enough.txt"]);

        await polling.PassAndSweepAsync();
        polling.Started.ShouldBe(["crumb old-enough.txt", "crumb too-young.txt"]);
    }

    /// <summary>One before the position of the sweep, one after it: the end of the span decides, not the place.</summary>
    [Fact]
    public async Task An_entity_that_comes_during_a_sweep_starts_its_crumb_once_wherever_it_is()
    {
        var polling = await StartAsync(On(null));
        polling.Volume.Put("b1", "b2", "b3", "b4");
        polling.Pass(TimeSpan.FromMinutes(10));

        await polling.TickAsync();
        await polling.TurnAsync();
        polling.Volume.Put("a", "c");
        polling.Pass(TimeSpan.FromMinutes(5));
        await polling.TurnAsync();

        polling.HasNextTurn.ShouldBeFalse();
        polling.Started.ShouldBe(["crumb b1", "crumb b2", "crumb b3", "crumb b4"]);

        await polling.PassAndSweepAsync();
        await polling.PassAndSweepAsync();
        polling.Started.Skip(4).ShouldBe(["crumb a", "crumb c"]);
    }

    [Fact]
    public async Task What_came_while_no_silo_ran_starts_afterwards()
    {
        var polling = await StartAsync(On(null));
        await polling.PassAndSweepAsync();

        polling.Volume.Put("a");
        polling.Pass(TimeSpan.FromDays(3));
        polling.Volume.Put("b");
        polling.Restart(On(null));
        await polling.StartAsync();
        await polling.PassAndSweepAsync();

        polling.Started.ShouldBe(["crumb a", "crumb b"]);
    }

    /// <summary>The clock of the silo counts only for the first start. After that all times are from the storage.</summary>
    [Theory]
    [InlineData(-60)]
    [InlineData(60)]
    public async Task The_clock_of_a_silo_may_be_wrong(int minutes)
    {
        var polling = await StartAsync(On(null));
        await polling.PassAndSweepAsync();
        polling.Clock.AdjustTime(polling.Clock.GetUtcNow().AddMinutes(minutes));

        for (var index = 0; index < 20; index++)
        {
            polling.Volume.Put($"{index:00}");
            await polling.PassAndSweepAsync();
        }

        polling.Started.ShouldBe(Enumerable.Range(0, 20).Select(static index => $"crumb {index:00}"));
        polling.Log.Entries.ShouldNotContain(static entry => entry.StartsWith("Warning"));
    }

    [Fact]
    public async Task A_first_start_in_the_future_of_the_storage_is_corrected()
    {
        var polling = new TestPolling(On(null));
        polling.Clock.AdjustTime(polling.Clock.GetUtcNow().AddHours(5));
        await polling.StartAsync();

        await polling.PassAndSweepAsync();
        polling.Log.Entries.ShouldHaveSingleItem().ShouldContain("A clock was wrong.");
        polling.Volume.Put("a");
        await polling.PassAndSweepAsync();

        polling.Started.ShouldBe(["crumb a"]);
        polling.Log.Entries.Count(static entry => entry.StartsWith("Warning")).ShouldBe(1);
    }

    /// <summary>The first tick comes an interval after the start. So what is too young for its sweep came after the start, and is new.</summary>
    [Fact]
    public async Task An_entity_too_young_for_the_sweep_that_corrects_the_start_is_not_lost()
    {
        var polling = new TestPolling(On(null));
        polling.Volume.Put("old");
        polling.Pass(Second);
        polling.Clock.AdjustTime(polling.Clock.GetUtcNow().AddHours(5));
        await polling.StartAsync();

        polling.Pass(polling.Settings.PoolingInterval - polling.Settings.SettlingTime);
        polling.Volume.Put("a");
        polling.Pass(polling.Settings.SettlingTime);
        await polling.SweepAsync();
        polling.Log.Entries.ShouldHaveSingleItem().ShouldContain("A clock was wrong.");
        polling.Started.ShouldBeEmpty();

        await polling.PassAndSweepAsync();
        await polling.PassAndSweepAsync();
        polling.Started.ShouldBe(["crumb a"]);
    }

    /// <summary>The end of the last sweep never moves back, or the entities between the two would start again.</summary>
    [Fact]
    public async Task A_settling_time_that_is_raised_starts_nothing_again()
    {
        var polling = await StartAsync(On(null));
        polling.Volume.Put("a");
        await polling.PassAndSweepAsync();
        var stored = polling.Stored;

        polling.Settings.SettlingTime = TimeSpan.FromMinutes(25);
        polling.Volume.Put("b");
        await polling.PassAndSweepAsync();
        await polling.PassAndSweepAsync();
        polling.Stored.ShouldBe(stored);
        polling.Started.ShouldBe(["crumb a"]);

        await polling.PassAndSweepAsync();
        await polling.PassAndSweepAsync();
        polling.Started.ShouldBe(["crumb a", "crumb b"]);
        polling.Log.Entries.ShouldNotContain(static entry => entry.StartsWith("Warning"));
    }

    [Fact]
    public async Task Only_a_synchronized_crumb_starts_for_a_changed_entity()
    {
        var polling = await StartAsync(On(null, "default"), On(null, "synchronized", synchronized: true));
        polling.Volume.Put("a");
        await polling.PassAndSweepAsync();
        polling.Started.ShouldBe(["default a", "synchronized a"]);

        polling.Volume.Put("a");
        await polling.PassAndSweepAsync();
        await polling.PassAndSweepAsync();

        polling.Started.Skip(2).ShouldBe(["synchronized a"]);
    }

    /// <summary>A synchronised crumb would otherwise start in the sweep of the creation and in the one of the change.</summary>
    [Fact]
    public async Task An_entity_that_changes_before_it_is_found_starts_each_crumb_once()
    {
        var polling = await StartAsync(On(null, "default"), On(null, "synchronized", synchronized: true));

        polling.Pass(TimeSpan.FromMinutes(9));
        polling.Volume.Put("a");
        polling.Pass(TimeSpan.FromSeconds(45));
        polling.Volume.Put("a");
        polling.Pass(TimeSpan.FromSeconds(15));
        await polling.SweepAsync();
        await polling.PassAndSweepAsync();
        await polling.PassAndSweepAsync();

        polling.Started.ShouldBe(["default a", "synchronized a"]);
    }

    [Fact]
    public async Task A_folder_of_a_hierarchical_storage_is_no_entity()
    {
        var polling = await StartAsync(On(null));
        polling.Volume.Put("in", new Dictionary<string, string> { ["hdi_isfolder"] = "true" });
        polling.Volume.Put("in/a", new Dictionary<string, string> { ["hdi_isfolder"] = "false" });
        polling.Volume.Put("in/b", new Dictionary<string, string> { ["author"] = "true" });

        await polling.PassAndSweepAsync();

        polling.Started.ShouldBe(["crumb in/a", "crumb in/b"]);
    }

    [Fact]
    public async Task A_state_that_is_lost_is_a_first_start_with_a_warning()
    {
        var polling = await StartAsync(On(null));
        polling.Volume.Put("a");
        polling.Pass(TimeSpan.FromMinutes(10));

        polling.Stored = new VolumeActionPoolingState(null);
        polling.Restart(On(null));
        await polling.SweepAsync();
        polling.Log.Entries.ShouldHaveSingleItem().ShouldBe("Warning: The state of the volume 'documents' is lost. Its crumbs start for the entities from now on.");

        polling.Volume.Put("b");
        await polling.PassAndSweepAsync();
        polling.Started.ShouldBe(["crumb b"]);
    }

    private static async Task<TestPolling> StartAsync(params ActionModel<VolumeActionAttribute, string>[] triggers)
    {
        var polling = new TestPolling(triggers);
        await polling.StartAsync();
        return polling;
    }
}
