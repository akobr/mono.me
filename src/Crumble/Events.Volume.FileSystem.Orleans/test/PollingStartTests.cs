using Orleans.Storage;
using Shouldly;
using Xunit;
using static _42.Crumble.Events.Volume.FileSystem.Orleans.UnitTests.TestPolling;

namespace _42.Crumble.Events.Volume.FileSystem.Orleans.UnitTests;

/// <summary>The first listing of a volume, or of a part of it: what is there is not new.</summary>
public class PollingStartTests
{
    private const string Registration = "register VolumePooling 00:10:00 00:10:00";

    /// <summary>With the first tick, one interval later, each file that comes until then would count as old.</summary>
    [Fact]
    public async Task The_first_start_begins_a_sweep_at_once_and_does_not_wait_for_it()
    {
        var polling = new TestPolling(On(null));
        polling.Folder.Write("old");

        (await polling.IsPoolingAsync()).ShouldBeFalse();
        await polling.StartAsync();
        polling.Calls.ShouldBe(["write", Registration]);
        polling.Folder.Listings.ShouldBeEmpty();
        polling.HasNextTurn.ShouldBeTrue();

        await polling.FinishAsync();
        polling.Stored.Parts.ShouldBe([string.Empty]);
        (await polling.IsPoolingAsync()).ShouldBeTrue();
        polling.Folder.Write("before the first tick");
        await polling.PassAndSweepAsync();

        polling.Started.ShouldBe(["crumb before the first tick"]);
        polling.Warnings.ShouldBeEmpty();
    }

    /// <summary>A disk that is mounted late must not start the crumbs of all its files.</summary>
    [Fact]
    public async Task The_first_listing_that_is_complete_is_the_first_start()
    {
        var polling = new TestPolling(On(null));
        polling.Folder.Write("old");
        var mount = polling.Folder.Unmount(keepsFolder: false);
        await polling.StartAndSweepAsync();
        polling.Stored.Parts.ShouldBe([]);
        polling.Warnings.ShouldBe(["The volume 'documents' cannot be read. Nothing is forgotten, and the next tick tries again."]);

        mount();
        await polling.PassAndSweepAsync();
        polling.Folder.Write("new");
        await polling.PassAndSweepAsync();

        polling.Started.ShouldBe(["crumb new"]);
    }

    [Fact]
    public async Task A_first_sweep_that_was_interrupted_begins_again()
    {
        var polling = new TestPolling(On(null));
        polling.Settings.PageSize = 1;
        polling.Folder.Write("a");
        polling.Folder.Write("b");
        await polling.StartAsync();
        await polling.TurnAsync();
        await polling.TurnAsync();

        polling.Restart(On(null));
        (await polling.IsPoolingAsync()).ShouldBeFalse();
        await polling.PassAndSweepAsync();
        polling.Started.ShouldBeEmpty();
        polling.Folder.Write("c");
        await polling.PassAndSweepAsync();

        polling.Started.ShouldBe(["crumb c"]);
    }

    /// <summary>The files of a part that no version has listed are old, and the ones of the other parts are not.</summary>
    [Fact]
    public async Task A_wider_filter_begins_a_sweep_at_once_and_its_files_are_old()
    {
        var polling = await CreateStartedAsync(On("in/**"));
        polling.Folder.Write("in/new");
        polling.Folder.Write("other/old");
        polling.Pass(TimeSpan.FromMinutes(1));

        polling.Restart(On("in/**"), On("other/**"));
        (await polling.IsPoolingAsync()).ShouldBeFalse();
        await polling.StartAndSweepAsync();
        polling.Started.ShouldBe(["crumb in/new"]);
        (await polling.IsPoolingAsync()).ShouldBeTrue();
        polling.Folder.Write("other/new");
        await polling.PassAndSweepAsync();

        polling.Started.ShouldBe(["crumb in/new", "crumb other/new"]);
        polling.Stored.Parts.ShouldBe(["in/", "other/"]);
    }

    /// <summary>The state in the middle of a sweep has files that have started, but the new part is not complete yet.</summary>
    [Fact]
    public async Task A_crash_before_a_new_part_is_listed_leaves_its_files_old()
    {
        var polling = await CreateStartedAsync(On("other/**"));
        polling.Folder.Write("in/old");
        polling.Folder.Write("other/new");
        polling.Pass(polling.Settings.PoolingInterval);
        polling.Settings.PageSize = 1;
        polling.Restart(On("in/**"), On("other/**"));
        await polling.StartAsync();

        while (!polling.Started.Any())
        {
            await polling.TurnAsync();
        }

        polling.Folder.Listings.ShouldNotContain("in/");
        polling.Stored.Parts.ShouldBe(["other/"]);
        polling.Restart(On("in/**"), On("other/**"));
        await polling.PassAndSweepAsync();
        await polling.PassAndSweepAsync();

        polling.Stored.Parts.ShouldBe(["in/", "other/"]);
        polling.Started.ShouldBe(["crumb other/new"]);
    }

    /// <summary>During an update the old and the new version take turns, and must not forget the files of each other.</summary>
    [Fact]
    public async Task A_part_that_no_filter_needs_any_more_keeps_its_files()
    {
        var polling = await CreateStartedAsync(On("in/**"), On("other/**"));
        polling.Folder.Write("in/a");
        polling.Folder.Write("other/a");
        await polling.PassAndSweepAsync();

        polling.Restart(On("in/**"));
        await polling.StartAndSweepAsync();
        polling.Folder.Write("in/b");
        polling.Folder.Write("other/b");
        await polling.PassAndSweepAsync();
        polling.Started.Count().ShouldBe(3);

        polling.Restart(On("**"));
        await polling.StartAndSweepAsync();
        polling.Started.Skip(3).ShouldBe(["crumb other/b"]);
        polling.Stored.Parts.ShouldBe([string.Empty]);
    }

    [Fact]
    public async Task A_silo_that_starts_later_changes_nothing()
    {
        var polling = await CreateStartedAsync(On("in/**"), On("other/**"));
        polling.Folder.Listings.Clear();

        polling.Restart(On("in/2026/*"));
        (await polling.IsPoolingAsync()).ShouldBeTrue();
        await polling.StartAsync();

        polling.HasNextTurn.ShouldBeFalse();
        polling.Calls.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_reminder_that_is_gone_is_registered_again()
    {
        var polling = await CreateStartedAsync(On(null));
        polling.HasReminder = false;

        (await polling.IsPoolingAsync()).ShouldBeFalse();
        await polling.StartAsync();

        polling.Calls.ShouldBe([Registration]);
        polling.HasNextTurn.ShouldBeFalse();
    }

    /// <summary>The silo of the new version has the crumb, and the grain is still on one of the old version.</summary>
    [Fact]
    public async Task A_part_that_another_silo_asks_for_is_listed_at_once()
    {
        var polling = await CreateStartedAsync(On("in/**"));
        polling.Folder.Write("other/old");

        (await polling.IsPoolingAsync("in/", "other/")).ShouldBeFalse();
        await polling.StartAndSweepAsync("in/", "other/");
        polling.Stored.Parts.ShouldBe(["in/", "other/"]);
        (await polling.IsPoolingAsync("in/", "other/")).ShouldBeTrue();
        polling.Folder.Write("other/new");

        // the old version does not look there any more, or it would take the file for one without a crumb
        await polling.PassAndSweepAsync();
        polling.Started.ShouldBeEmpty();
        polling.Restart(On("in/**"), On("other/**"));
        await polling.PassAndSweepAsync();

        polling.Started.ShouldBe(["crumb other/new"]);
    }

    /// <summary>The new silo says all folders that it needs. The old one must not sweep a listed one whose crumb it does not have.</summary>
    [Fact]
    public async Task A_part_that_another_silo_asks_for_and_that_is_listed_is_left_alone()
    {
        var polling = await CreateStartedAsync(On("in/**"), On("other/**"));
        polling.Restart(On("in/**"));
        polling.Folder.Write("other/new");
        polling.Folder.Write("third/old");
        polling.Pass(polling.Settings.PoolingInterval);

        await polling.StartAndSweepAsync("in/", "other/", "third/");
        polling.Stored.Parts.ShouldBe(["in/", "other/", "third/"]);
        polling.Restart(On("in/**"), On("other/**"), On("third/**"));
        await polling.PassAndSweepAsync();

        polling.Started.ShouldBe(["crumb other/new"]);
    }

    /// <summary>A silo that joins does not wait for a page, and its part comes right after the sweep that runs.</summary>
    [Fact]
    public async Task A_part_that_is_asked_for_during_a_sweep_is_listed_after_it()
    {
        var polling = await CreateStartedAsync(On("in/**"));
        polling.Settings.PageSize = 1;
        polling.Folder.Write("in/a");
        polling.Folder.Write("other/old");
        polling.Pass(polling.Settings.PoolingInterval);
        await polling.TickAsync();
        await polling.TurnAsync();

        (await polling.IsPoolingAsync("other/")).ShouldBeTrue();
        await polling.FinishAsync();

        polling.Started.ShouldBe(["crumb in/a"]);
        polling.Stored.Parts.ShouldBe(["in/", "other/"]);
    }

    /// <summary>The call comes in the middle of the last page, when the sweep has already chosen its parts.</summary>
    [Fact]
    public async Task A_part_that_is_asked_for_during_the_last_write_is_listed_after_it()
    {
        var polling = await CreateStartedAsync(On("in/**"));
        polling.Folder.Write("in/a");
        polling.OnWrite = async () => (await polling.IsPoolingAsync("other/")).ShouldBeTrue();

        await polling.PassAndSweepAsync();

        polling.Stored.Parts.ShouldBe(["in/", "other/"]);
    }

    /// <summary>It is not tried again and again: the next tick is enough for a disk that is away.</summary>
    [Fact]
    public async Task A_part_that_is_asked_for_waits_for_the_next_tick_when_the_volume_cannot_be_read()
    {
        var polling = await CreateStartedAsync(On("in/**"));
        var mount = polling.Folder.Unmount(keepsFolder: false);

        await polling.StartAndSweepAsync("other/");
        polling.Warnings.ShouldHaveSingleItem();
        mount();
        await polling.PassAndSweepAsync();

        polling.Stored.Parts.ShouldBe(["in/", "other/"]);
    }

    /// <summary>The reminder comes after the state, so a reminder alone means that the state was lost.</summary>
    [Fact]
    public async Task A_lost_state_is_a_first_start_with_a_warning()
    {
        var polling = await CreateStartedAsync(On(null));
        polling.Folder.Write("a");
        polling.Stored = new FileVolumeEventPoolingState(Parts: null);
        polling.Restart(On(null));

        await polling.PassAndSweepAsync();
        polling.Folder.Write("b");
        await polling.PassAndSweepAsync();

        polling.Warnings.ShouldBe(["The state of the volume 'documents' is lost. Its crumbs start for the entities from now on."]);
        polling.Started.ShouldBe(["crumb b"]);
    }

    [Fact]
    public async Task A_start_that_another_activation_was_first_with_takes_its_state()
    {
        var polling = new TestPolling(On(null));
        polling.OnWrite = () =>
        {
            polling.Stored = new FileVolumeEventPoolingState([string.Empty]);
            polling.OnWrite = static () => Task.CompletedTask;
            throw new InconsistentStateException("other");
        };

        await polling.StartAsync();

        polling.Calls.ShouldBe(["write", "read", Registration]);
        polling.HasNextTurn.ShouldBeFalse();
    }

    /// <summary>A silo without the folder keeps the reminder, because another silo can have it.</summary>
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task A_silo_that_does_not_have_the_folder_lists_nothing(bool hasVolume, bool hasFileSystem)
    {
        var polling = await CreateStartedAsync(On("in/**"));
        polling.Folder.Write("in/a");
        polling.Folder.Listings.Clear();
        polling.Map = hasVolume ? polling.Map : new VolumeMap();
        polling.Restart(hasFileSystem ? polling.Folder.View : null, On("in/**"));

        // also when a silo that has the folder asks for a part that nobody has listed yet
        await polling.StartAsync("in/", "other/");
        polling.HasNextTurn.ShouldBeFalse();
        await polling.PassAndSweepAsync();

        polling.Folder.Listings.ShouldBeEmpty();
        polling.HasReminder.ShouldBeTrue();
        polling.Warnings.ShouldBe(["The volume 'documents' is not polled, because its grain is on a silo that has no crumb for it or no volume events."]);
    }
}
