using Shouldly;
using Xunit;
using static _42.Crumble.Events.Volume.FileSystem.Orleans.UnitTests.TestPolling;

namespace _42.Crumble.Events.Volume.FileSystem.Orleans.UnitTests;

/// <summary>Which files are new or changed, and what starts for them.</summary>
public class FoundFileTests
{
    private static readonly TimeSpan Year = TimeSpan.FromDays(365);

    [Fact]
    public async Task A_new_file_starts_its_crumb_once()
    {
        var polling = await CreateStartedAsync(On(null));
        polling.Folder.Write("in/a.txt");

        await polling.PassAndSweepAsync();
        await polling.PassAndSweepAsync();

        polling.Started.ShouldBe(["crumb in/a.txt"]);
        polling.Warnings.ShouldBeEmpty();
        polling.Log.Entries.ShouldContain("Information: The volume 'documents' is swept: 1 files listed, 1 of them new or changed, 1 crumbs started.");
    }

    /// <summary>A trigger that goes by the times of a file misses these.</summary>
    [Fact]
    public async Task A_file_that_was_finished_before_the_last_sweep_and_comes_now_is_new()
    {
        var polling = await CreateStartedAsync(On(null));
        polling.Folder.Write("here");
        await polling.PassAndSweepAsync();
        polling.Folder.MoveIn("moved", Year);
        polling.Folder.MoveIn("unpacked/2024/a", Year);
        polling.Folder.MoveIn("unpacked/2024/b", TimeSpan.FromDays(100_000));

        await polling.PassAndSweepAsync();

        polling.Started.ShouldBe(["crumb here", "crumb moved", "crumb unpacked/2024/a", "crumb unpacked/2024/b"], ignoreOrder: true);
    }

    /// <summary>"Changed" is another time or length, and not a later time: a file that is renamed over this one can be older.</summary>
    [Theory]
    [InlineData(0, "other")]
    [InlineData(0, "content")]
    [InlineData(365, "content")]
    [InlineData(1, "longer content")]
    public async Task A_changed_file_starts_only_the_crumbs_that_run_one_at_a_time(int ageInDays, string content)
    {
        var polling = await CreateStartedAsync(On("*.txt", "once"), On("*.txt", "each", synchronized: true), On("*.csv", "other", synchronized: true));
        polling.Folder.MoveIn("a.txt", TimeSpan.FromDays(1));
        await polling.PassAndSweepAsync();
        polling.Started.ShouldBe(["once a.txt", "each a.txt"]);

        polling.Folder.MoveIn("a.txt", TimeSpan.FromDays(ageInDays), content);
        await polling.PassAndSweepAsync();
        await polling.PassAndSweepAsync();

        polling.Started.Skip(2).ShouldBe(["each a.txt"]);
    }

    [Fact]
    public async Task A_change_without_a_crumb_for_it_is_remembered_and_the_next_one_starts()
    {
        var polling = await CreateStartedAsync(On(null));
        polling.Folder.Write("a");
        await polling.PassAndSweepAsync();
        polling.Folder.Write("a", "changed");
        await polling.PassAndSweepAsync();

        polling.Restart(On(null, "each", synchronized: true));
        await polling.PassAndSweepAsync();
        polling.Started.ShouldBe(["crumb a"]);

        polling.Folder.Write("a", "changed again");
        await polling.PassAndSweepAsync();
        polling.Started.ShouldBe(["crumb a", "each a"]);
    }

    [Fact]
    public async Task A_sweep_without_news_stores_nothing()
    {
        var polling = await CreateStartedAsync(On(null));
        polling.Folder.Write("in/a");
        await polling.PassAndSweepAsync();
        polling.Calls.ShouldBe(["start crumb in/a", "write"]);
        polling.Calls.Clear();
        polling.Log.Clear();

        await polling.PassAndSweepAsync();

        polling.Calls.ShouldBeEmpty();
        polling.Log.Entries.ShouldBe(["Debug: The volume 'documents' is swept: 1 files listed, 0 of them new or changed, 0 crumbs started."]);
    }

    /// <summary>A limit of the polling: nobody has looked while the file was away.</summary>
    [Fact]
    public async Task A_file_that_is_deleted_and_created_again_between_two_sweeps_is_changed()
    {
        var polling = await CreateStartedAsync(On(null, "once"), On(null, "each", synchronized: true));
        polling.Folder.Write("a");
        await polling.PassAndSweepAsync();

        polling.Folder.Delete("a");
        polling.Folder.Write("a");
        await polling.PassAndSweepAsync();

        polling.Started.ShouldBe(["once a", "each a", "each a"]);
    }

    [Fact]
    public async Task A_file_that_a_sweep_has_missed_is_new_when_it_comes_back()
    {
        var polling = await CreateStartedAsync(On(null));
        polling.Folder.Write("keeps/the/volume/full");
        polling.Folder.Write("a");
        polling.Folder.Write("in/2026/b");
        await polling.PassAndSweepAsync();
        polling.Folder.Delete("a");
        polling.Folder.Delete("in/");
        await polling.PassAndSweepAsync();
        new KnownFiles(polling.Stored.Files).Folders.ShouldBe(["keeps/the/volume/"]);

        polling.Folder.MoveIn("a", Year);
        polling.Folder.MoveIn("in/2026/b", Year);
        await polling.PassAndSweepAsync();

        polling.Started.Skip(3).ShouldBe(["crumb a", "crumb in/2026/b"], ignoreOrder: true);
    }

    [Fact]
    public async Task A_file_or_a_folder_with_another_name_is_new()
    {
        var polling = await CreateStartedAsync(On(null));
        polling.Folder.Write("a");
        polling.Folder.Write("one/b");
        await polling.PassAndSweepAsync();

        polling.Folder.Rename("a", "c");
        polling.Folder.Rename("one/", "two/");
        await polling.PassAndSweepAsync();

        polling.Started.Skip(2).ShouldBe(["crumb c", "crumb two/b"], ignoreOrder: true);
    }

    [Fact]
    public async Task A_file_with_another_content_but_the_same_time_and_length_is_not_noticed()
    {
        var polling = await CreateStartedAsync(On(null, synchronized: true));
        var time = polling.Clock.GetUtcNow();
        polling.Folder.Write("a", "one");
        await polling.PassAndSweepAsync();

        polling.Folder.MoveIn("a", polling.Clock.GetUtcNow() - time, "two");
        await polling.PassAndSweepAsync();

        polling.Started.ShouldBe(["crumb a"]);
    }

    [Fact]
    public async Task A_crumb_with_several_filters_starts_once_for_a_file()
    {
        var polling = await CreateStartedAsync(On("in/**"), On("**/*.txt"), On("in/*.csv", "other"));
        polling.Folder.Write("in/a.txt");

        await polling.PassAndSweepAsync();

        polling.Started.ShouldBe(["crumb in/a.txt"]);
    }

    /// <summary>A file that no filter matches is known. Otherwise each file of the folder would start the crumb of a later version.</summary>
    [Fact]
    public async Task A_file_that_no_filter_matches_is_remembered()
    {
        var polling = await CreateStartedAsync(On("in/*.csv"));
        polling.Folder.Write("in/a.txt");
        await polling.PassAndSweepAsync();

        polling.Restart(On("in/*.txt"));
        await polling.StartAndSweepAsync();
        await polling.PassAndSweepAsync();
        polling.Folder.Write("in/b.txt");
        await polling.PassAndSweepAsync();

        polling.Started.ShouldBe(["crumb in/b.txt"]);
    }

    /// <summary>The start of a filter can end inside a name, and a listing shows only of a whole folder what is gone.</summary>
    [Fact]
    public async Task A_filter_that_ends_in_a_name_needs_the_whole_folder()
    {
        var polling = await CreateStartedAsync(On("in/invoice-*"));
        polling.Stored.Parts.ShouldBe(["in/"]);
        polling.Folder.Write("in/invoice-1");
        polling.Folder.Write("in/order-1");
        polling.Folder.Write("other/invoice-2");

        await polling.PassAndSweepAsync();

        polling.Started.ShouldBe(["crumb in/invoice-1"]);
        new KnownFiles(polling.Stored.Files).Count.ShouldBe(2);
        polling.Folder.Listings.ShouldNotContain("other/");
    }

    /// <summary>Also on Windows: the walk takes the names from the listings, and never opens the folder of a filter.</summary>
    [Fact]
    public async Task A_folder_in_other_letters_is_another_one()
    {
        var polling = await CreateStartedAsync(On("in/**"));
        polling.Folder.Write("IN/a");

        await polling.PassAndSweepAsync();

        polling.Started.ShouldBeEmpty();
        polling.Folder.Listings.ShouldAllBe(static path => path.Length == 0);
    }

    [Fact]
    public async Task Names_that_no_path_can_have_start_nothing_and_one_warning_has_their_number()
    {
        var polling = await CreateStartedAsync(On("in/**"));
        polling.Folder.Write("in/fine");
        polling.Folder.Write("in/ends with a dot.");
        polling.Folder.Write("in/nul.txt");
        polling.Folder.Write("in/aux/a");
        polling.Folder.Write("in/more/con");
        polling.Folder.Write("other/nul");
        polling.Folder.Write("nul");
        polling.Folder.Write("in/" + FileStorage.CreatePartialName());

        await polling.PassAndSweepAsync();

        polling.Started.ShouldBe(["crumb in/fine"]);
        polling.Warnings.ShouldHaveSingleItem().ShouldStartWith("The volume 'documents' has 4 files or folders with names that no path can have, such as 'in/");
    }

    /// <summary>Nothing in the folder of the filter can start a crumb, and only the log can say why.</summary>
    [Fact]
    public async Task A_name_that_no_path_can_have_is_a_warning_above_the_folder_of_a_filter_too()
    {
        var polling = await CreateStartedAsync(On("aux/in/**"));
        polling.Folder.Write("aux/in/a");
        polling.Folder.Write("nul/a");

        await polling.PassAndSweepAsync();

        polling.Started.ShouldBeEmpty();
        polling.Warnings.ShouldBe(["The volume 'documents' has 1 files or folders with names that no path can have, such as 'aux'. They start no crumb."]);
    }

    [Fact]
    public async Task A_link_is_not_there()
    {
        var polling = await CreateStartedAsync(On("in/**"), On("link/**"));
        polling.Folder.AddFile(polling.Folder.Path.GetFullPath("/other/a"), new("outside"));
        polling.Folder.CreateFolder("link", isLink: true);
        polling.Folder.CreateFolder("in", isLink: false);
        polling.Folder.CreateFolder("in/link", isLink: true);
        polling.Folder.File.CreateSymbolicLink(polling.Folder.Path.Join(polling.Folder.Root, "in", "file"), polling.Folder.Path.GetFullPath("/other/a"));

        await polling.PassAndSweepAsync();

        polling.Started.ShouldBeEmpty();
        polling.Warnings.ShouldBeEmpty();
        polling.Folder.Listings.ShouldNotContain(static path => path.EndsWith("link/", StringComparison.Ordinal));
    }

    /// <summary>The log has the crumb, and nothing tries it again, as for every other volume.</summary>
    [Fact]
    public async Task A_crumb_that_cannot_start_does_not_stop_the_others()
    {
        var polling = await CreateStartedAsync(On(null));
        polling.Folder.Write("a");
        polling.Folder.Write("b");
        polling.OnStart = static path => path == "a" ? throw new InvalidOperationException() : Task.CompletedTask;

        await polling.PassAndSweepAsync();
        polling.OnStart = static _ => Task.CompletedTask;
        await polling.PassAndSweepAsync();

        polling.Started.ShouldBe(["crumb b"]);
        polling.Log.Entries.ShouldContain("Error: Unable to start crumb of key 'crumb' for 'a' of the volume 'documents'.");
    }
}
