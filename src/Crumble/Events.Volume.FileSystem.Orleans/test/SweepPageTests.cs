using Orleans.Storage;
using Shouldly;
using Xunit;
using static _42.Crumble.Events.Volume.FileSystem.Orleans.UnitTests.TestPolling;

namespace _42.Crumble.Events.Volume.FileSystem.Orleans.UnitTests;

/// <summary>The pages of a sweep: what is stored when, and what an interruption leaves.</summary>
public class SweepPageTests
{
    private const string NotStored =
        "The state of the volume 'documents' cannot be stored, and no crumb starts until it is. It has {0} files in {1} bytes, which can be too large for the grain storage.";

    /// <summary>A crash starts the crumbs of at most one page again.</summary>
    [Fact]
    public async Task The_state_is_stored_after_each_page_that_has_started_a_crumb()
    {
        var polling = await CreateStartedAsync(On("*.txt"));
        polling.Settings.PageSize = 3;
        Array.ForEach(["a.txt", "b.txt", "c.txt", "d.csv", "e.csv", "f.csv", "g.txt"], name => polling.Folder.Write(name));

        await polling.PassAndSweepAsync();

        // the folder itself counts as one
        polling.Calls.ShouldBe(["start crumb a.txt", "start crumb b.txt", "write", "start crumb c.txt", "write", "start crumb g.txt", "write"]);
    }

    /// <summary>A folder that is larger than a page is listed once, and its files that are gone are known only at its end.</summary>
    [Fact]
    public async Task A_large_folder_goes_over_several_pages()
    {
        var polling = await CreateStartedAsync(On(null));
        var names = Enumerable.Range(0, 20).Select(static number => $"in/{number:00}").ToArray();
        Array.ForEach(names, name => polling.Folder.Write(name));
        await polling.PassAndSweepAsync();
        polling.Started.Count().ShouldBe(20);
        polling.Settings.PageSize = 7;
        polling.Folder.Delete("in/03");
        polling.Folder.Delete("in/19");
        polling.Folder.Write("in/20");
        polling.Folder.Listings.Clear();

        await polling.PassAndSweepAsync();

        polling.Folder.Listings.ShouldBe([string.Empty, "in/"]);
        polling.Started.Skip(20).ShouldBe(["crumb in/20"]);
        new KnownFiles(polling.Stored.Files).Count.ShouldBe(19);
    }

    /// <summary>A tick can come while the sweep before is still running.</summary>
    [Fact]
    public async Task A_tick_during_a_sweep_does_not_begin_another_one()
    {
        var polling = await CreateStartedAsync(On(null));
        polling.Settings.PageSize = 1;
        polling.Folder.Write("a");
        polling.Folder.Write("b");
        polling.Pass(polling.Settings.PoolingInterval);
        polling.Folder.Listings.Clear();

        await polling.TickAsync();
        await polling.TurnAsync();
        await polling.TickAsync();
        await polling.FinishAsync();

        polling.Folder.Listings.ShouldBe([string.Empty]);
        polling.Started.ShouldBe(["crumb a", "crumb b"]);
    }

    [Fact]
    public async Task A_silo_that_crashes_leaves_the_rest_of_the_files_to_the_next_one()
    {
        var polling = await CreateStartedAsync(On(null));
        polling.Settings.PageSize = 2;
        Array.ForEach(["a", "b", "c", "d"], name => polling.Folder.Write(name));
        polling.Pass(polling.Settings.PoolingInterval);
        await polling.TickAsync();
        await polling.TurnAsync();
        await polling.TurnAsync();
        polling.Started.ShouldBe(["crumb a", "crumb b", "crumb c"]);

        polling.Restart(On(null));
        await polling.SweepAsync();

        polling.Started.ShouldBe(["crumb a", "crumb b", "crumb c", "crumb d"]);
    }

    /// <summary>The state says for each file whether it is done. So a file starts all its crumbs or none, and no crumb starts twice.</summary>
    [Fact]
    public async Task A_silo_that_stops_finishes_the_file_and_stores_it()
    {
        var polling = await CreateStartedAsync(On(null, "one"), On(null, "two"));
        Array.ForEach(["a", "b", "c"], name => polling.Folder.Write(name));
        polling.OnStart = path =>
        {
            if (path == "b")
            {
                polling.Stop();
            }

            return Task.CompletedTask;
        };

        await polling.PassAndSweepAsync();
        polling.Calls.ShouldBe(["start one a", "start two a", "start one b", "start two b", "write"]);
        polling.HasNextTurn.ShouldBeFalse();
        polling.OnStart = static _ => Task.CompletedTask;
        polling.Restart(On(null, "one"), On(null, "two"));
        await polling.SweepAsync();

        polling.Started.Skip(4).ShouldBe(["one c", "two c"]);
        polling.Warnings.ShouldBeEmpty();
    }

    /// <summary>The cluster does not take the call any more, so the crumb has not started, and the file is not done.</summary>
    [Fact]
    public async Task A_crumb_that_cannot_start_because_the_silo_stops_starts_later()
    {
        var polling = await CreateStartedAsync(On(null));
        polling.Folder.Write("a");
        polling.Folder.Write("b");
        polling.OnStart = path =>
        {
            if (path == "b")
            {
                polling.Stop();
                throw new InvalidOperationException("The silo stops.");
            }

            return Task.CompletedTask;
        };

        await polling.PassAndSweepAsync();
        polling.Calls.ShouldBe(["start crumb a", "write"]);
        polling.OnStart = static _ => Task.CompletedTask;
        polling.Restart(On(null));
        await polling.SweepAsync();

        polling.Started.ShouldBe(["crumb a", "crumb b"]);
    }

    [Fact]
    public async Task A_silo_that_stops_does_not_wait_for_a_disk_that_hangs()
    {
        var polling = await CreateStartedAsync(On(null));
        using var listed = new ManualResetEventSlim();
        using var hangs = new ManualResetEventSlim();
        polling.Folder.Write("a");
        polling.Folder.AfterListing = _ =>
        {
            listed.Set();
            hangs.Wait(TimeSpan.FromSeconds(30));
        };

        var sweep = polling.PassAndSweepAsync();
        listed.Wait(TimeSpan.FromSeconds(30)).ShouldBeTrue();
        polling.Stop();
        await sweep.WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken);
        hangs.Set();

        polling.Started.ShouldBeEmpty();
        polling.Calls.ShouldBeEmpty();
    }

    /// <summary>Otherwise each tick could start the crumbs of another page, and a crash would start all of them again.</summary>
    [Fact]
    public async Task Nothing_starts_until_the_state_is_stored()
    {
        var polling = await CreateStartedAsync(On(null));
        polling.Settings.PageSize = 2;
        Array.ForEach(["a", "b", "c", "d"], name => polling.Folder.Write(name));
        polling.OnWrite = static () => throw new TimeoutException();

        await polling.PassAndSweepAsync();
        await polling.PassAndSweepAsync();
        await polling.PassAndSweepAsync();
        polling.Started.ShouldBe(["crumb a"]);
        polling.Warnings.Distinct().ShouldBe([string.Format(null, NotStored, 1, 21)]);
        polling.Warnings.Count().ShouldBe(3);

        polling.OnWrite = static () => Task.CompletedTask;
        await polling.PassAndSweepAsync();
        polling.Started.ShouldBe(["crumb a", "crumb b", "crumb c", "crumb d"]);
    }

    /// <summary>Only files that are gone make the state smaller, so the sweep has to forget them while it cannot be stored.</summary>
    [Fact]
    public async Task A_state_that_is_too_large_gets_smaller_when_files_are_deleted()
    {
        var polling = await CreateStartedAsync(On("in/**"));
        FileVolumeEventPoolingState? last = null;
        polling.Folder.Write("other");
        Array.ForEach(["in/a", "in/b"], name => polling.Folder.Write(name));
        await polling.PassAndSweepAsync();
        polling.OnWrite = () => throw new InvalidOperationException("The entity is too large.");
        polling.Folder.Write("in/c");
        await polling.PassAndSweepAsync();
        polling.Started.Count().ShouldBe(3);

        // new files neither start nor count, and the ones that are gone are forgotten
        polling.Folder.Write("in/d");
        polling.Folder.Delete("in/a");
        polling.Folder.Delete("in/b");
        var writes = 0;
        polling.OnWrite = () => ++writes == 1 ? throw new InvalidOperationException("The entity is too large.") : Task.CompletedTask;
        await polling.PassAndSweepAsync();
        last = polling.Stored;
        polling.Started.Count().ShouldBe(3);
        new KnownFiles(last.Files).Count.ShouldBe(1);

        await polling.PassAndSweepAsync();
        polling.Started.Skip(3).ShouldBe(["crumb in/d"]);
    }

    /// <summary>A sweep that only forgets remembers no file of a new part. If the part counted as listed then, all its old files would be new.</summary>
    [Fact]
    public async Task A_part_is_not_listed_while_the_state_cannot_be_stored()
    {
        var polling = await CreateStartedAsync(On("other/**"));
        polling.Folder.Write("in/old");
        polling.Folder.Write("other/new");
        polling.Pass(polling.Settings.PoolingInterval);
        polling.Settings.PageSize = 1;
        var writes = 0;
        polling.OnWrite = () => ++writes <= 2 ? throw new TimeoutException() : Task.CompletedTask;
        polling.Restart(On("in/**"), On("other/**"));

        // the crumb has started before the sweep comes to the new part, and the state after it cannot be stored
        await polling.StartAndSweepAsync();
        writes.ShouldBe(1);
        polling.Folder.Listings.ShouldNotContain("in/");

        // neither can it now, so this sweep only forgets
        await polling.PassAndSweepAsync();
        writes.ShouldBe(2);
        polling.Folder.Listings.ShouldContain("in/");

        await polling.PassAndSweepAsync();
        await polling.PassAndSweepAsync();

        polling.Stored.Parts.ShouldBe(["in/", "other/"]);
        polling.Started.ShouldBe(["crumb other/new"]);
    }

    /// <summary>Another activation has written the state, and Orleans has to end this one.</summary>
    [Fact]
    public async Task A_state_of_another_activation_ends_this_one()
    {
        var polling = await CreateStartedAsync(On(null));
        polling.Folder.Write("a");
        polling.OnWrite = static () => throw new InconsistentStateException("other");

        await Should.ThrowAsync<InconsistentStateException>(polling.PassAndSweepAsync);

        polling.Warnings.ShouldBeEmpty();
    }
}
