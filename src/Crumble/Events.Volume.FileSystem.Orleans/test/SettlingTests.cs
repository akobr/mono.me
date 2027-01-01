using Shouldly;
using Xunit;
using static _42.Crumble.Events.Volume.FileSystem.Orleans.UnitTests.TestPolling;

namespace _42.Crumble.Events.Volume.FileSystem.Orleans.UnitTests;

/// <summary>The look at a file before its crumbs start: it can be too young, in use, or not as the listing has it.</summary>
public class SettlingTests
{
    [Fact]
    public async Task A_file_that_is_too_young_starts_at_the_next_sweep()
    {
        var polling = await CreateStartedAsync(On(null));
        polling.Folder.Write("a");
        polling.Pass(TimeSpan.FromSeconds(30) - TimeSpan.FromTicks(1));

        await polling.SweepAsync();
        polling.Started.ShouldBeEmpty();
        polling.Calls.ShouldBeEmpty();
        polling.Pass(TimeSpan.FromTicks(1));
        await polling.SweepAsync();

        polling.Started.ShouldBe(["crumb a"]);
    }

    /// <summary>A known file that waits keeps its old time. Otherwise its change would be lost, or it would become a new file.</summary>
    [Fact]
    public async Task A_changed_file_that_is_too_young_is_still_a_changed_one_at_the_next_sweep()
    {
        var polling = await CreateStartedAsync(On(null, "once"), On(null, "each", synchronized: true));
        polling.Folder.Write("a");
        await polling.PassAndSweepAsync();
        polling.Folder.Write("a", "changed");

        await polling.SweepAsync();
        polling.Started.ShouldBe(["once a", "each a"]);
        await polling.PassAndSweepAsync();

        polling.Started.ShouldBe(["once a", "each a", "each a"]);
    }

    /// <summary>A clock can be a little off. A time that is further away comes from a copy or an archive, which is complete.</summary>
    [Theory]
    [InlineData(1, false)]
    [InlineData(29, false)]
    [InlineData(30, true)]
    [InlineData(1_000_000, true)]
    public async Task A_time_in_the_future_waits_only_when_it_is_close(int seconds, bool starts)
    {
        var polling = await CreateStartedAsync(On(null));
        polling.Folder.MoveIn("a", TimeSpan.FromSeconds(-seconds));

        await polling.SweepAsync();

        polling.Started.Any().ShouldBe(starts);
    }

    /// <summary>It is normal that a program still writes it. To open it would also be in the way of this program.</summary>
    [Fact]
    public async Task A_file_that_is_too_young_is_not_opened()
    {
        var polling = await CreateStartedAsync(On(null));
        polling.Folder.Write("a");
        polling.Folder.Lock("a");

        await polling.SweepAsync();

        polling.Warnings.ShouldBeEmpty();
    }

    /// <summary>Another program has it for itself alone, or the application has no right to read it.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_file_that_nobody_can_open_starts_in_the_first_sweep_that_can(bool isLocked)
    {
        Action<TestFolder, string, bool> block = isLocked ? static (folder, path, isOn) => folder.Lock(path, isOn) : static (folder, path, isOn) => folder.Deny(path, isOn);
        var polling = await CreateStartedAsync(On(null, "once"), On(null, "each", synchronized: true));
        polling.Folder.Write("in/new");
        polling.Folder.Write("in/changed");
        block(polling.Folder, "in/new", true);
        await polling.PassAndSweepAsync();
        polling.Started.ShouldBe(["once in/changed", "each in/changed"]);
        polling.Warnings.ShouldBe(["The file 'in/new' of the volume 'documents' cannot be opened. Its crumbs start in the first sweep that can open it."]);

        polling.Folder.Write("in/changed", "changed");
        block(polling.Folder, "in/changed", true);
        await polling.PassAndSweepAsync();
        polling.Started.Count().ShouldBe(2);

        block(polling.Folder, "in/changed", false);
        block(polling.Folder, "in/new", false);
        await polling.PassAndSweepAsync();
        polling.Started.Skip(2).ShouldBe(["each in/changed", "once in/new", "each in/new"], ignoreOrder: true);
    }

    [Fact]
    public async Task A_file_that_is_deleted_after_the_listing_is_no_problem()
    {
        var polling = await CreateStartedAsync(On(null));
        polling.Folder.Write("in/a");
        polling.Folder.Write("in/b");
        polling.Folder.AfterListing = folder =>
        {
            if (folder == "in/")
            {
                polling.Folder.Delete("in/a");
            }
        };

        await polling.PassAndSweepAsync();

        polling.Started.ShouldBe(["crumb in/b"]);
        polling.Warnings.ShouldBeEmpty();
    }

    /// <summary>On NTFS the listing of a folder has old values of a file that is open. The ones of the file itself count.</summary>
    [Fact]
    public async Task The_time_and_the_length_of_the_file_count_and_not_the_ones_of_the_listing()
    {
        var polling = await CreateStartedAsync(On(null, synchronized: true));
        polling.Folder.Write("finished");
        polling.Folder.Write("written");
        polling.Pass(polling.Settings.PoolingInterval);
        polling.Folder.AfterListing = _ =>
        {
            polling.Folder.MoveIn("finished", TimeSpan.FromMinutes(1), "longer content");
            polling.Folder.Write("written", "longer content");
        };

        await polling.SweepAsync();
        polling.Started.ShouldBe(["crumb finished"]);

        polling.Folder.AfterListing = static _ => { };
        await polling.PassAndSweepAsync();
        await polling.PassAndSweepAsync();
        polling.Started.ShouldBe(["crumb finished", "crumb written"]);
    }

    /// <summary>The listing says that the file has changed, and the file itself says that it has not.</summary>
    [Fact]
    public async Task A_known_file_with_an_old_value_in_the_listing_starts_nothing()
    {
        var polling = await CreateStartedAsync(On(null, synchronized: true));
        polling.Folder.MoveIn("a", TimeSpan.FromDays(1), "final");
        await polling.PassAndSweepAsync();
        var time = polling.Folder.File.GetLastWriteTimeUtc(polling.Folder.Path.Join(polling.Folder.Root, "a"));
        polling.Folder.MoveIn("a", TimeSpan.FromDays(3), "old");
        polling.Folder.AfterListing = _ => polling.Folder.MoveIn("a", polling.Clock.GetUtcNow().UtcDateTime - time, "final");

        await polling.PassAndSweepAsync();

        polling.Started.ShouldBe(["crumb a"]);
    }

    [Fact]
    public async Task A_file_that_becomes_a_link_after_the_listing_starts_nothing()
    {
        var polling = await CreateStartedAsync(On(null));
        var outside = polling.Folder.Path.GetFullPath("/other/secret");
        polling.Folder.AddFile(outside, new("outside"));
        polling.Folder.Write("a");
        polling.Folder.AfterListing = _ =>
        {
            polling.Folder.Delete("a");
            polling.Folder.File.CreateSymbolicLink(polling.Folder.Path.Join(polling.Folder.Root, "a"), outside);
        };

        await polling.PassAndSweepAsync();

        polling.Started.ShouldBeEmpty();
    }

    [Fact]
    public async Task Without_a_settling_time_a_file_starts_at_once()
    {
        var polling = await CreateStartedAsync(On(null));
        polling.Settings.SettlingTime = TimeSpan.Zero;
        polling.Folder.Write("a");

        await polling.SweepAsync();

        polling.Started.ShouldBe(["crumb a"]);
    }
}
