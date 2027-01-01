using Shouldly;
using Xunit;
using static _42.Crumble.Events.Volume.FileSystem.Orleans.UnitTests.TestPolling;

namespace _42.Crumble.Events.Volume.FileSystem.Orleans.UnitTests;

/// <summary>A disk that is not mounted, and folders that are gone or that the application may not read.</summary>
public class MissingFolderTests
{
    private const string Empty =
        "The volume 'documents' had files, and now it has nothing at all. Its disk may not be mounted, so nothing is forgotten. A file that comes back with another time or length is new.";

    private const string Unreadable = "The volume 'documents' cannot be read. Nothing is forgotten, and the next tick tries again.";

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_disk_that_comes_back_starts_nothing(bool keepsFolder)
    {
        var polling = await CreateStartedAsync(On(null));
        polling.Folder.Write("a");
        polling.Folder.Write("in/b");
        await polling.PassAndSweepAsync();

        var mount = polling.Folder.Unmount(keepsFolder);
        await polling.PassAndSweepAsync();
        await polling.PassAndSweepAsync();
        mount();
        await polling.PassAndSweepAsync();

        polling.Started.Count().ShouldBe(2);
        polling.Warnings.ShouldBe(keepsFolder ? [Empty] : [Unreadable, Unreadable]);
        polling.Stored.WasEmpty.ShouldBeFalse();
    }

    /// <summary>The folder is an inbox that a program empties each day. Without the mark the file would only be a changed one.</summary>
    [Fact]
    public async Task A_file_with_the_same_name_each_day_is_new_each_day()
    {
        var polling = await CreateStartedAsync(On("*.csv", "once"), On("*.csv", "each", synchronized: true));
        polling.Folder.Write("report.csv");
        await polling.PassAndSweepAsync();

        for (var day = 0; day < 2; day++)
        {
            polling.Folder.Delete("report.csv");
            await polling.PassAndSweepAsync();
            polling.Stored.WasEmpty.ShouldBeTrue();
            polling.Restart(On("*.csv", "once"), On("*.csv", "each", synchronized: true));
            polling.Folder.Write("report.csv");
            await polling.PassAndSweepAsync();
            await polling.PassAndSweepAsync();
        }

        polling.Started.ShouldBe(["once report.csv", "each report.csv", "once report.csv", "each report.csv", "once report.csv", "each report.csv"]);
        polling.Stored.WasEmpty.ShouldBeFalse();
    }

    /// <summary>While it waits it must not become a known file, or the next sweep finds only a change.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_file_that_waits_after_an_empty_volume_is_still_new(bool isLocked)
    {
        var polling = await CreateStartedAsync(On(null));
        polling.Folder.Write("a");
        await polling.PassAndSweepAsync();
        polling.Folder.Delete("a");
        await polling.PassAndSweepAsync();
        polling.Folder.Write("a", "another");

        if (isLocked)
        {
            polling.Pass(polling.Settings.PoolingInterval);
            polling.Folder.Lock("a");
        }

        await polling.SweepAsync();
        polling.Stored.WasEmpty.ShouldBeFalse();
        polling.Folder.Lock("a", isLocked: false);
        await polling.PassAndSweepAsync();

        polling.Started.ShouldBe(["crumb a", "crumb a"]);
    }

    /// <summary>The sweep that ends is the one that clears the mark: after a crash in the middle the other files are still new.</summary>
    [Fact]
    public async Task The_mark_of_an_empty_volume_stays_until_a_sweep_is_complete()
    {
        var polling = await CreateStartedAsync(On(null));
        polling.Folder.Write("a");
        polling.Folder.Write("b");
        await polling.PassAndSweepAsync();
        polling.Folder.Delete("a");
        polling.Folder.Delete("b");
        await polling.PassAndSweepAsync();
        polling.Folder.Write("a", "another");
        polling.Folder.Write("b", "another");

        polling.Settings.PageSize = 2;
        polling.Pass(polling.Settings.PoolingInterval);
        await polling.TickAsync();
        await polling.TurnAsync();
        polling.Started.Count().ShouldBe(3);
        polling.Stored.WasEmpty.ShouldBeTrue();
        polling.Restart(On(null));
        await polling.PassAndSweepAsync();

        polling.Started.Skip(2).ShouldBe(["crumb a", "crumb b"], ignoreOrder: true);
    }

    /// <summary>The sweep has read all files, but not all of their crumbs have started.</summary>
    [Fact]
    public async Task The_mark_of_an_empty_volume_stays_when_the_silo_stops_in_the_last_page()
    {
        var polling = await CreateStartedAsync(On(null));
        polling.Folder.Write("a");
        polling.Folder.Write("b");
        await polling.PassAndSweepAsync();
        polling.Folder.Delete("a");
        polling.Folder.Delete("b");
        await polling.PassAndSweepAsync();
        polling.Folder.Write("a", "another");
        polling.Folder.Write("b", "another");
        polling.OnStart = _ =>
        {
            polling.Stop();
            return Task.CompletedTask;
        };

        await polling.PassAndSweepAsync();
        polling.Started.Count().ShouldBe(3);
        polling.Restart(On(null));
        polling.OnStart = static _ => Task.CompletedTask;
        await polling.PassAndSweepAsync();

        polling.Started.Skip(2).ShouldBe(["crumb a", "crumb b"], ignoreOrder: true);
    }

    /// <summary>The program that fills the volume gives the right to its folder a moment later.</summary>
    [Fact]
    public async Task The_mark_of_an_empty_volume_stays_for_a_folder_that_cannot_be_read()
    {
        var polling = await CreateStartedAsync(On(null));
        polling.Folder.Write("in/report.csv");
        polling.Folder.Write("other/a");
        await polling.PassAndSweepAsync();
        polling.Folder.Delete("in/");
        polling.Folder.Delete("other/");
        await polling.PassAndSweepAsync();
        polling.Folder.Write("in/report.csv", "another");
        polling.Folder.Write("other/a", "another");
        polling.Folder.Deny("in/");

        await polling.PassAndSweepAsync();
        polling.Started.Skip(2).ShouldBe(["crumb other/a"]);
        polling.Stored.UnreadSinceEmpty.ShouldBe(["in/"]);
        polling.Folder.Deny("in/", isDenied: false);
        polling.Folder.Write("other/a", "changed");
        await polling.PassAndSweepAsync();
        await polling.PassAndSweepAsync();

        polling.Started.Skip(3).ShouldBe(["crumb in/report.csv"]);
        polling.Stored.UnreadSinceEmpty.ShouldBe([]);
    }

    /// <summary>During an update the first sweep after the empty volume can run on a silo that has no crumb for the folder.</summary>
    [Fact]
    public async Task The_mark_of_an_empty_volume_stays_for_a_folder_that_a_silo_does_not_need()
    {
        var polling = await CreateStartedAsync(On("in/**"), On("out/**"));
        polling.Folder.Write("in/report.csv");
        await polling.PassAndSweepAsync();
        polling.Folder.Delete("in/");
        await polling.PassAndSweepAsync();
        polling.Folder.Write("in/report.csv", "another");
        polling.Restart(On("out/**"));
        await polling.PassAndSweepAsync();

        polling.Restart(On("in/**"), On("out/**"));
        await polling.PassAndSweepAsync();

        polling.Started.ShouldBe(["crumb in/report.csv", "crumb in/report.csv"]);
    }

    /// <summary>The folder that is empty can be the place of a disk, and what is on it was there before.</summary>
    [Fact]
    public async Task A_new_part_is_not_listed_while_the_volume_is_empty()
    {
        var polling = await CreateStartedAsync(On("in/**"));
        polling.Folder.Write("in/a");
        polling.Folder.Write("out/old");
        await polling.PassAndSweepAsync();
        var mount = polling.Folder.Unmount();
        await polling.PassAndSweepAsync();

        polling.Restart(On("in/**"), On("out/**"));
        await polling.StartAndSweepAsync();
        await polling.PassAndSweepAsync();
        polling.Stored.Parts.ShouldBe(["in/"]);
        mount();
        await polling.PassAndSweepAsync();
        polling.Folder.Write("out/new");
        await polling.PassAndSweepAsync();

        polling.Started.ShouldBe(["crumb in/a", "crumb out/new"]);
        polling.Warnings.ShouldBe([Empty, CreateWarning("out/")]);
    }

    /// <summary>Somebody who looks for a file that started nothing has to find the folder in the log.</summary>
    [Fact]
    public async Task Each_new_part_has_its_warning_while_the_volume_is_empty()
    {
        var polling = await CreateStartedAsync(On("in/**"));
        polling.Folder.Write("in/a");
        await polling.PassAndSweepAsync();
        var mount = polling.Folder.Unmount();
        await polling.PassAndSweepAsync();

        await polling.StartAndSweepAsync("out/");
        await polling.StartAndSweepAsync("later/");
        await polling.PassAndSweepAsync();
        polling.Warnings.ShouldBe([Empty, CreateWarning("out/"), CreateWarning("later/")]);
        mount();
        await polling.PassAndSweepAsync();
        _ = polling.Folder.Unmount();
        await polling.StartAndSweepAsync("last/");

        polling.Warnings.Skip(3).ShouldBe([Empty, CreateWarning("last/")]);
    }

    [Fact]
    public async Task A_volume_that_never_had_a_file_can_be_empty()
    {
        var polling = await CreateStartedAsync(On(null));

        await polling.PassAndSweepAsync();

        polling.Calls.ShouldBeEmpty();
        polling.Warnings.ShouldBeEmpty();
    }

    /// <summary>Something else is in the volume, so its disk is there, and the file was deleted.</summary>
    [Fact]
    public async Task A_volume_with_anything_in_it_is_not_empty()
    {
        var polling = await CreateStartedAsync(On("in/**"));
        polling.Folder.Write("in/a");
        polling.Folder.Write("lost+found/x");
        await polling.PassAndSweepAsync();

        polling.Folder.Delete("in/");
        await polling.PassAndSweepAsync();

        polling.Warnings.ShouldBeEmpty();
        new KnownFiles(polling.Stored.Files).Count.ShouldBe(0);
    }

    /// <summary>A sweep skips them, but a disk that is not mounted does not have them.</summary>
    [Theory]
    [InlineData("nul", false)]
    [InlineData("nul/", false)]
    [InlineData("link/", true)]
    public async Task A_volume_with_something_that_no_path_can_have_is_not_empty(string path, bool isLink)
    {
        var polling = await CreateStartedAsync(On("in/**"));
        polling.Folder.Write("in/a");
        await polling.PassAndSweepAsync();

        if (path.EndsWith('/'))
        {
            polling.Folder.CreateFolder(path, isLink);
        }
        else
        {
            polling.Folder.Write(path);
        }

        polling.Folder.Delete("in/");
        await polling.PassAndSweepAsync();

        polling.Warnings.ShouldBeEmpty();
        new KnownFiles(polling.Stored.Files).Count.ShouldBe(0);
    }

    [Fact]
    public async Task A_folder_that_cannot_be_read_for_a_while_keeps_its_files_and_the_ones_below()
    {
        var polling = await CreateStartedAsync(On("in/**"));
        polling.Folder.Write("in/a/1");
        polling.Folder.Write("in/a/below/2");
        polling.Folder.Write("in/b/3");
        await polling.PassAndSweepAsync();
        polling.Folder.Deny("in/a/");
        polling.Folder.Write("in/a/below/4");
        polling.Folder.Write("in/b/5");

        await polling.PassAndSweepAsync();
        polling.Started.Skip(3).ShouldBe(["crumb in/b/5"]);
        polling.Stored.Unlisted.ShouldBe([]);
        polling.Folder.Deny("in/a/", isDenied: false);
        await polling.PassAndSweepAsync();

        // it was listed before, so the file that came in the meantime is new
        polling.Started.Skip(4).ShouldBe(["crumb in/a/below/4"]);
        polling.Warnings.ShouldBe(["The folder 'in/a/' of the volume 'documents' cannot be read. What is known of its files stays as it is."]);
    }

    /// <summary>When a right is given later, the files that were always there must not start their crumbs all at once.</summary>
    [Fact]
    public async Task The_files_of_a_folder_that_no_sweep_could_read_are_old()
    {
        var polling = new TestPolling(On("in/**"));
        polling.Folder.Write("in/a/old");
        polling.Folder.Write("in/a/below/old");
        polling.Folder.Write("in/b/old");
        polling.Folder.Deny("in/a/");
        await polling.StartAndSweepAsync();
        polling.Stored.Unlisted.ShouldBe(["in/a/"]);

        await polling.PassAndSweepAsync();
        polling.Stored.Unlisted.ShouldBe(["in/a/"]);
        polling.Folder.Deny("in/a/", isDenied: false);
        await polling.PassAndSweepAsync();
        polling.Started.ShouldBeEmpty();
        polling.Stored.Unlisted.ShouldBe([]);

        polling.Folder.Write("in/a/below/new");
        await polling.PassAndSweepAsync();
        polling.Started.ShouldBe(["crumb in/a/below/new"]);
    }

    /// <summary>The folder above can be read now, and one below cannot. So only that one is left.</summary>
    [Fact]
    public async Task A_folder_below_an_unlisted_one_can_be_the_next_unlisted_one()
    {
        var polling = new TestPolling(On(null));
        polling.Folder.Write("a/old");
        polling.Folder.Write("a/b/old");
        polling.Folder.Deny("a/");
        polling.Folder.Deny("a/b/");
        await polling.StartAndSweepAsync();
        polling.Folder.Deny("a/", isDenied: false);

        await polling.PassAndSweepAsync();
        polling.Stored.Unlisted.ShouldBe(["a/b/"]);
        polling.Folder.Deny("a/b/", isDenied: false);
        polling.Folder.Write("a/new");
        await polling.PassAndSweepAsync();

        polling.Started.ShouldBe(["crumb a/new"]);
        polling.Stored.Unlisted.ShouldBe([]);
    }

    /// <summary>After a crash in the middle, the rest of its files must still be old.</summary>
    [Fact]
    public async Task An_unlisted_folder_stays_one_until_the_sweep_that_reads_it_is_complete()
    {
        var polling = new TestPolling(On("in/**"), On("other/**"));
        polling.Folder.Write("in/old");
        polling.Folder.Write("other/old");
        polling.Folder.Deny("in/");
        await polling.StartAndSweepAsync();
        polling.Folder.Deny("in/", isDenied: false);
        polling.Folder.Write("other/new");

        polling.Settings.PageSize = 1;
        polling.Pass(polling.Settings.PoolingInterval);
        await polling.TickAsync();

        while (!polling.Started.Any())
        {
            await polling.TurnAsync();
        }

        polling.Stored.Unlisted.ShouldBe(["in/"]);
        polling.Restart(On("in/**"), On("other/**"));
        await polling.PassAndSweepAsync();

        polling.Started.ShouldBe(["crumb other/new"]);
        polling.Stored.Unlisted.ShouldBe([]);
    }

    [Fact]
    public async Task An_unlisted_folder_that_is_deleted_is_none_any_more()
    {
        var polling = new TestPolling(On(null));
        polling.Folder.Write("a/b/old");
        polling.Folder.Write("c");
        polling.Folder.Deny("a/b/");
        await polling.StartAndSweepAsync();
        polling.Stored.Unlisted.ShouldBe(["a/b/"]);

        polling.Folder.Delete("a/");
        await polling.PassAndSweepAsync();
        polling.Stored.Unlisted.ShouldBe([]);
        polling.Folder.Deny("a/b/", isDenied: false);
        polling.Folder.Write("a/b/new");
        await polling.PassAndSweepAsync();

        polling.Started.ShouldBe(["crumb a/b/new"]);
    }

    /// <summary>The folder that cannot be read is above the ones of the filters, and nobody knows whether these are there.</summary>
    [Fact]
    public async Task The_parts_below_a_folder_that_cannot_be_read_are_unlisted()
    {
        var polling = new TestPolling(On("data/in/**"), On("data/out/**"), On("other/**"));
        polling.Folder.Write("data/in/old");
        polling.Folder.Deny("data/");
        await polling.StartAndSweepAsync();
        polling.Stored.Unlisted.ShouldBe(["data/in/", "data/out/"]);
        polling.Folder.Deny("data/", isDenied: false);

        await polling.PassAndSweepAsync();
        polling.Stored.Unlisted.ShouldBe([]);
        polling.Folder.Write("data/in/new");
        polling.Folder.Write("data/out/new");
        await polling.PassAndSweepAsync();

        polling.Started.ShouldBe(["crumb data/in/new", "crumb data/out/new"], ignoreOrder: true);
    }

    /// <summary>The filter needs only a folder below the unlisted one. It is listed now, whatever the one above is.</summary>
    [Fact]
    public async Task A_narrower_filter_below_an_unlisted_folder_finds_new_files()
    {
        var polling = new TestPolling(On("a/**"));
        polling.Folder.Write("a/b/old");
        polling.Folder.Deny("a/");
        await polling.StartAndSweepAsync();
        polling.Folder.Deny("a/", isDenied: false);

        polling.Restart(On("a/b/**"));
        await polling.StartAndSweepAsync();
        await polling.PassAndSweepAsync();
        polling.Started.ShouldBeEmpty();
        polling.Folder.Write("a/b/new");
        polling.Folder.Write("a/old");
        await polling.PassAndSweepAsync();
        polling.Started.ShouldBe(["crumb a/b/new"]);

        polling.Restart(On("a/**"));
        polling.Folder.Write("a/b/newer");
        await polling.PassAndSweepAsync();
        polling.Started.ShouldBe(["crumb a/b/new", "crumb a/b/newer"]);
        polling.Stored.Parts.ShouldBe(["a/"]);
    }

    /// <summary>It is the same as for a folder that cannot be listed, and not a problem of each folder in it.</summary>
    [Fact]
    public async Task A_folder_that_can_only_be_listed_cannot_be_read()
    {
        var polling = new TestPolling(On(null));
        polling.Folder.Write("in/a/old");
        polling.Folder.Write("in/b/old");
        polling.Folder.Close("in/");

        await polling.StartAndSweepAsync();

        polling.Stored.Unlisted.ShouldBe(["in/"]);
        polling.Warnings.ShouldBe(["The folder 'in/' of the volume 'documents' cannot be read. What is known of its files stays as it is."]);
    }

    /// <summary>With nothing but folders in it, all of them could look like folders that nobody may read.</summary>
    [Fact]
    public async Task A_volume_that_can_only_be_listed_cannot_be_read()
    {
        var polling = new TestPolling(On(null));
        polling.Folder.Write("in/old");
        polling.Folder.Write("out/old");
        polling.Folder.Close(string.Empty);

        await polling.StartAndSweepAsync();

        polling.Stored.Parts.ShouldBe([]);
        polling.Warnings.ShouldBe([Unreadable]);
    }

    /// <summary>The volume itself is a part, and one day it cannot be read.</summary>
    [Fact]
    public async Task A_volume_that_cannot_be_read_forgets_nothing()
    {
        var polling = await CreateStartedAsync(On(null));
        polling.Folder.Write("a");
        await polling.PassAndSweepAsync();
        polling.Folder.Deny(string.Empty);

        await polling.PassAndSweepAsync();
        polling.Folder.Deny(string.Empty, isDenied: false);
        await polling.PassAndSweepAsync();

        polling.Started.ShouldBe(["crumb a"]);
        polling.Warnings.ShouldBe([Unreadable]);
    }

    /// <summary>One mount that nobody can read must not stop the events of the whole volume, and is no problem when no filter needs it.</summary>
    [Theory]
    [InlineData(null, false, 1)]
    [InlineData(null, true, 1)]
    [InlineData("in/**", false, 0)]
    public async Task A_mount_that_is_dead_or_foreign_leaves_the_other_folders_alone(string? filter, bool isForeign, int warnings)
    {
        var polling = await CreateStartedAsync(On(filter));
        polling.Folder.Write("mount/1");
        await polling.PassAndSweepAsync();
        var started = polling.Started.ToArray();
        polling.Folder.Kill("mount/", isForeign);
        polling.Folder.Write("in/2");

        await polling.PassAndSweepAsync();
        polling.Started.ShouldBe([.. started, "crumb in/2"]);
        polling.Warnings.Count().ShouldBe(warnings);
        polling.Folder.Revive("mount/");
        await polling.PassAndSweepAsync();

        polling.Started.ShouldBe([.. started, "crumb in/2"]);
    }

    /// <summary>The walk still has most of the folders left, and none of them answers.</summary>
    [Fact]
    public async Task A_volume_that_dies_between_two_folders_has_one_warning()
    {
        var polling = await CreateStartedAsync(On(null));
        string[] folders = [.. Enumerable.Range(0, 10).Select(static number => $"{number}/")];
        Array.ForEach(folders, folder => polling.Folder.Write(folder + "a"));
        await polling.PassAndSweepAsync();
        var files = polling.Stored.Files;
        ActAfterListing(polling, () => Array.ForEach([string.Empty, .. folders], folder => polling.Folder.Kill(folder)), "5/");

        await polling.PassAndSweepAsync();

        polling.Warnings.ShouldBe([Unreadable]);
        polling.Stored.Files.ShouldBe(files);
    }

    [Fact]
    public async Task A_folder_that_is_deleted_during_the_sweep_is_no_problem()
    {
        var polling = await CreateStartedAsync(On(null));
        polling.Folder.Write("a/1");
        polling.Folder.Write("b/2");
        await polling.PassAndSweepAsync();
        ActAfterListing(polling, () => polling.Folder.Delete("a/"));
        polling.Folder.Write("b/3");

        await polling.PassAndSweepAsync();
        polling.Started.Skip(2).ShouldBe(["crumb b/3"]);
        new KnownFiles(polling.Stored.Files).Count.ShouldBe(3);
        await polling.PassAndSweepAsync();

        new KnownFiles(polling.Stored.Files).Folders.ShouldBe(["b/"]);
        polling.Warnings.ShouldBeEmpty();
    }

    /// <summary>It looks like the folders are deleted one by one, but the whole disk was removed.</summary>
    [Theory]
    [InlineData("", true, Empty)]
    [InlineData("", false, Unreadable)]
    [InlineData("b/", true, Empty)]
    [InlineData("b/", false, Unreadable)]
    public async Task A_disk_that_is_removed_during_the_sweep_forgets_nothing(string after, bool keepsFolder, string warning)
    {
        var polling = await CreateStartedAsync(On(null));
        polling.Folder.Write("a/1");
        polling.Folder.Write("b/2");
        await polling.PassAndSweepAsync();
        var files = polling.Stored.Files;
        var mount = static () => { };
        ActAfterListing(polling, () => mount = polling.Folder.Unmount(keepsFolder), after);

        await polling.PassAndSweepAsync();
        polling.Stored.Files.ShouldBe(files);
        polling.Warnings.ShouldBe([warning]);
        polling.Folder.Listings.ShouldContain(after);
        mount();
        await polling.PassAndSweepAsync();

        polling.Started.Count().ShouldBe(2);
    }

    /// <summary>On Linux a listing goes on then, and has names without files.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("b/")]
    public async Task A_disk_that_is_removed_during_a_listing_forgets_nothing(string during)
    {
        var polling = await CreateStartedAsync(On(null));
        polling.Folder.Write("1");
        polling.Folder.Write("b/2");
        await polling.PassAndSweepAsync();
        var files = polling.Stored.Files;
        var mount = static () => { };
        ActDuringListing(polling, () => mount = polling.Folder.Unmount(), during);

        await polling.PassAndSweepAsync();
        polling.Stored.Files.ShouldBe(files);
        polling.Warnings.ShouldBe([Empty]);
        mount();
        await polling.PassAndSweepAsync();

        polling.Started.Count().ShouldBe(2);
    }

    /// <summary>Nothing is known yet, but the first sweep has seen that there are files. So this is not a volume that is empty.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("b/")]
    public async Task A_disk_that_is_removed_during_the_first_sweep_has_its_first_listing_later(string during)
    {
        var polling = new TestPolling(On(null));
        polling.Folder.Write("old");
        polling.Folder.Write("a/old");
        polling.Folder.Write("b/old");
        var mount = static () => { };
        ActDuringListing(polling, () => mount = polling.Folder.Unmount(), during);

        await polling.StartAndSweepAsync();
        await polling.PassAndSweepAsync();
        await polling.StartAndSweepAsync();
        polling.Stored.Parts.ShouldBe([]);
        polling.Warnings.ShouldBe([Empty, CreateWarning(string.Empty)]);
        mount();
        await polling.PassAndSweepAsync();
        polling.Folder.Write("new");
        await polling.PassAndSweepAsync();

        polling.Started.ShouldBe(["crumb new"]);
    }

    /// <summary>At the end of the listing the disk is back, and only some files were not there when somebody looked at them.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("b/")]
    public async Task A_disk_that_is_away_for_a_moment_during_a_listing_forgets_nothing(string during)
    {
        var polling = await CreateStartedAsync(On(null));
        polling.Folder.Write("1");
        polling.Folder.Write("b/2");
        await polling.PassAndSweepAsync();
        ActDuringListing(polling, () => ActAfterListing(polling, polling.Folder.Unmount(), during), during);

        await polling.PassAndSweepAsync();
        new KnownFiles(polling.Stored.Files).Count.ShouldBe(2);
        await polling.PassAndSweepAsync();

        polling.Started.Count().ShouldBe(2);
        polling.Warnings.ShouldBeEmpty();
    }

    /// <summary>A known file is new when it comes back changed after an empty volume, also when the first sweep just misses it.</summary>
    [Fact]
    public async Task The_mark_of_an_empty_volume_stays_for_a_file_that_is_gone_during_the_listing()
    {
        var polling = await CreateStartedAsync(On(null));
        polling.Folder.Write("in/report.csv");
        polling.Folder.Write("in/same");
        await polling.PassAndSweepAsync();
        var mount = polling.Folder.Unmount();
        await polling.PassAndSweepAsync();
        mount();
        polling.Folder.Write("in/report.csv", "another");
        ActDuringListing(polling, () => ActAfterListing(polling, polling.Folder.Unmount(), "in/"), "in/");

        await polling.PassAndSweepAsync();
        polling.Stored.WasEmpty.ShouldBeFalse();
        polling.Stored.UnreadSinceEmpty.ShouldBe(["in/"]);
        await polling.PassAndSweepAsync();
        polling.Started.Skip(2).ShouldBe(["crumb in/report.csv"]);
        polling.Stored.UnreadSinceEmpty.ShouldBe([]);
        polling.Folder.Write("in/report.csv", "changed");
        await polling.PassAndSweepAsync();

        polling.Started.Count().ShouldBe(3);
    }

    [Fact]
    public async Task A_file_that_is_deleted_during_the_listing_is_forgotten_by_the_next_sweep()
    {
        var polling = await CreateStartedAsync(On(null));
        polling.Folder.Write("a");
        polling.Folder.Write("b");
        await polling.PassAndSweepAsync();
        ActDuringListing(polling, () => polling.Folder.Delete("a"));

        await polling.PassAndSweepAsync();
        await polling.PassAndSweepAsync();
        new KnownFiles(polling.Stored.Files).Count.ShouldBe(1);
        polling.Folder.Write("a");
        await polling.PassAndSweepAsync();

        polling.Started.ShouldBe(["crumb a", "crumb b", "crumb a"], ignoreOrder: true);
    }

    /// <summary>A volume with its folders and without its files would have lost them.</summary>
    [Fact]
    public async Task A_disk_that_is_mounted_during_the_listing_forgets_nothing()
    {
        var polling = await CreateStartedAsync(On(null));
        polling.Folder.Write("1");
        polling.Folder.Write("b/2");
        await polling.PassAndSweepAsync();
        ActAfterListing(polling, polling.Folder.Unmount());

        await polling.PassAndSweepAsync();
        new KnownFiles(polling.Stored.Files).Count.ShouldBe(2);
        await polling.PassAndSweepAsync();

        polling.Started.Count().ShouldBe(2);
    }

    /// <summary>The files of a page are opened one by one, and none of them can be.</summary>
    [Fact]
    public async Task A_volume_that_loses_its_rights_during_the_sweep_has_one_warning()
    {
        var polling = await CreateStartedAsync(On(null));
        polling.Folder.Write("a/1");
        polling.Folder.Write("a/2");
        polling.Folder.Write("a/3");
        polling.Folder.AfterListing = path => SetRights(polling.Folder, path != "a/");

        await polling.PassAndSweepAsync();
        polling.Started.ShouldBeEmpty();
        polling.Warnings.ShouldBe([Unreadable]);
        polling.Folder.AfterListing = static _ => { };
        SetRights(polling.Folder, areThere: true);
        await polling.PassAndSweepAsync();

        polling.Started.ShouldBe(["crumb a/1", "crumb a/2", "crumb a/3"], ignoreOrder: true);

        static void SetRights(TestFolder folder, bool areThere)
        {
            folder.Deny(string.Empty, !areThere);
            Array.ForEach(["a/1", "a/2", "a/3"], path => folder.Lock(path, !areThere));
        }
    }

    private static string CreateWarning(string part)
    {
        return $"The volume 'documents' has nothing in it, so '{part}' cannot be listed for the first time. The files that are there at the first listing start no crumb.";
    }

    private static void ActDuringListing(TestPolling polling, Action act, string during = "")
    {
        polling.Folder.DuringListing = path =>
        {
            if (path == during)
            {
                polling.Folder.DuringListing = static _ => { };
                act();
            }
        };
    }

    private static void ActAfterListing(TestPolling polling, Action act, string after = "")
    {
        polling.Folder.AfterListing = path =>
        {
            if (path == after)
            {
                polling.Folder.AfterListing = static _ => { };
                act();
            }
        };
    }
}
