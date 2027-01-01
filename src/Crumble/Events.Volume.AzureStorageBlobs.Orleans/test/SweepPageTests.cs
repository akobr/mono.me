using Azure;
using Orleans.Storage;
using Shouldly;
using Xunit;
using static _42.Crumble.Events.Volume.AzureStorageBlobs.Orleans.UnitTests.TestPolling;

namespace _42.Crumble.Events.Volume.AzureStorageBlobs.Orleans.UnitTests;

/// <summary>A sweep goes from page to page, and goes on where it was after everything that can go wrong with one.</summary>
public class SweepPageTests
{
    private static readonly string[] SevenNames = ["1", "2", "3", "4", "5", "6", "7"];

    private static readonly string[] SevenStarts = [.. SevenNames.Select(static name => $"crumb {name}")];

    public static TheoryData<string> Failures => ["missing", "unreachable", "bad request"];

    [Fact]
    public async Task The_position_is_stored_after_each_page()
    {
        var polling = await StartWithSevenAsync();
        var from = polling.Stored.SweptUntil;
        var until = polling.Volume.Clock.GetUtcNow() - polling.Settings.SettlingTime;

        await polling.TickAsync();
        polling.Volume.Pages.ShouldBeEmpty();
        await polling.TurnAsync();
        ShouldBeAt(polling, from, until, "4");
        await polling.TurnAsync();
        ShouldBeAt(polling, from, until, "7");
        polling.Started.ShouldBe(SevenStarts[..6]);
        await polling.TurnAsync();

        polling.Stored.ShouldBe(new VolumeEventPoolingState(until));
        polling.HasNextTurn.ShouldBeFalse();
        polling.Started.ShouldBe(SevenStarts);
    }

    [Fact]
    public async Task Another_silo_goes_on_from_the_stored_position()
    {
        var polling = await StartWithSevenAsync();
        await polling.TickAsync();
        await polling.TurnAsync();

        polling.Restart(On(null));
        await polling.StartAsync();
        await polling.PassAndSweepAsync();
        await polling.PassAndSweepAsync();

        polling.Started.ShouldBe(SevenStarts);
    }

    [Fact]
    public async Task A_tick_during_a_sweep_changes_nothing()
    {
        var polling = await StartWithSevenAsync();
        await polling.TickAsync();
        await polling.TurnAsync();

        await polling.TickAsync();
        await polling.SweepAsync();

        polling.Started.ShouldBe(SevenStarts);
        polling.Volume.Pages.Count.ShouldBe(3);
    }

    [Fact]
    public async Task An_empty_page_is_not_the_end()
    {
        var polling = await StartWithSevenAsync();
        polling.Volume.HasEmptyPages = true;

        await polling.SweepAsync();

        polling.Started.ShouldBe(SevenStarts);
        polling.Volume.Pages.Count.ShouldBe(6);
    }

    /// <summary>However long the storage is away, the crumbs of the page must not start at each tick.</summary>
    [Fact]
    public async Task A_position_that_cannot_be_stored_holds_the_sweep()
    {
        var polling = await StartWithSevenAsync();
        polling.OnWrite = static () => throw new InvalidOperationException("storage");

        for (var tick = 0; tick < 5; tick++)
        {
            await polling.TickAsync();
            await polling.TurnAsync();
            polling.HasNextTurn.ShouldBeFalse();
        }

        polling.Volume.Pages.Count.ShouldBe(1);
        polling.Started.ShouldBe(SevenStarts[..3]);

        polling.OnWrite = static () => Task.CompletedTask;
        await polling.SweepAsync();
        polling.Started.ShouldBe(SevenStarts);
    }

    /// <summary>
    /// Orleans can move a grain to another silo with its state from memory. The name of the mark is the one of the version
    /// before, whose silos are in the same cluster during an update.
    /// </summary>
    [Fact]
    public async Task A_grain_that_moves_knows_that_its_position_is_not_stored()
    {
        var polling = await StartWithSevenAsync();
        polling.OnWrite = static () => throw new InvalidOperationException("storage");
        await polling.TickAsync();
        await polling.TurnAsync();

        polling.Move(On(null)).ShouldBe(["_isStored: False"]);
        await polling.SweepAsync();
        polling.Started.ShouldBe(SevenStarts[..3]);

        polling.OnWrite = static () => Task.CompletedTask;
        await polling.SweepAsync();
        polling.Started.ShouldBe(SevenStarts);
    }

    [Fact]
    public async Task The_end_of_a_sweep_that_cannot_be_stored_starts_nothing_again()
    {
        var polling = new TestPolling(On(null));
        await polling.StartAsync();
        polling.Volume.Put("a");
        polling.OnWrite = static () => throw new InvalidOperationException("storage");
        await polling.PassAndSweepAsync();
        polling.Volume.Put("b");
        await polling.PassAndSweepAsync();
        polling.Started.ShouldBe(["crumb a"]);

        polling.OnWrite = static () => Task.CompletedTask;
        await polling.PassAndSweepAsync();
        polling.Started.ShouldBe(["crumb a", "crumb b"]);
    }

    /// <summary>Orleans ends the activation when this exception leaves the timer.</summary>
    [Fact]
    public async Task A_state_that_another_activation_has_written_ends_this_one()
    {
        var polling = await StartWithSevenAsync();
        polling.OnWrite = static () => throw new InconsistentStateException("other");
        await polling.TickAsync();

        await Should.ThrowAsync<InconsistentStateException>(polling.TurnAsync());

        polling.HasNextTurn.ShouldBeFalse();
    }

    [Fact]
    public async Task A_refused_token_begins_the_same_sweep_again()
    {
        var polling = await StartWithSevenAsync();
        var from = polling.Stored.SweptUntil;
        await polling.TickAsync();
        await polling.TurnAsync();
        polling.Volume.OnList = static _ => throw new RequestFailedException(400, "marker");
        await polling.TurnAsync();

        polling.HasNextTurn.ShouldBeFalse();
        polling.Stored.ShouldBe(new VolumeEventPoolingState(from));
        polling.Log.Entries.Last().ShouldStartWith("Warning: The storage refuses to go on with the listing of the volume 'documents'.");

        polling.Volume.OnList = static _ => Task.CompletedTask;
        await polling.PassAndSweepAsync();
        polling.Started.Skip(3).ShouldBe(SevenStarts);
    }

    [Theory]
    [MemberData(nameof(Failures))]
    public async Task A_page_that_cannot_be_listed_is_listed_at_the_next_tick(string failure)
    {
        var polling = await StartWithSevenAsync();
        var stored = polling.Stored;
        polling.Volume.OnList = _ => throw CreateFailure(failure);

        for (var tick = 0; tick < 3; tick++)
        {
            await polling.PassAndSweepAsync();
            polling.Stored.ShouldBe(stored);
            polling.Log.Entries.Count().ShouldBe(tick + 1);
            polling.Log.Entries.Last().ShouldStartWith("Warning: Unable to finish a page of the volume 'documents'.");
        }

        polling.Volume.OnList = static _ => Task.CompletedTask;
        await polling.PassAndSweepAsync();
        polling.Started.ShouldBe(SevenStarts);
    }

    [Fact]
    public async Task A_failure_in_the_middle_goes_on_with_the_same_page()
    {
        var polling = await StartWithSevenAsync();
        await polling.TickAsync();
        await polling.TurnAsync();
        polling.Volume.OnList = _ => throw CreateFailure("unreachable");
        await polling.TurnAsync();
        await polling.PassAndSweepAsync();

        polling.Volume.OnList = static _ => Task.CompletedTask;
        await polling.PassAndSweepAsync();

        polling.Started.ShouldBe(SevenStarts);
        polling.Volume.Pages.Select(static page => page.Token).ShouldBe([null, "4", "4", "4", "7"]);
    }

    /// <summary>The client of Azure would wait ten minutes, and other calls to the grain with it.</summary>
    [Fact]
    public async Task A_listing_that_hangs_is_given_up_after_a_minute()
    {
        var polling = await StartWithSevenAsync();
        polling.Volume.OnList = static cancellation => Task.Delay(Timeout.Infinite, cancellation);
        await polling.TickAsync();
        var turn = polling.TurnAsync();

        polling.Pass(TimeSpan.FromSeconds(59));
        turn.IsCompleted.ShouldBeFalse();
        polling.Pass(TimeSpan.FromSeconds(1));
        await turn.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        polling.HasNextTurn.ShouldBeFalse();
        polling.Log.Entries.ShouldHaveSingleItem().ShouldStartWith("Warning: Unable to finish a page");
        polling.Volume.OnList = static _ => Task.CompletedTask;
        await polling.PassAndSweepAsync();
        polling.Started.ShouldBe(SevenStarts);
    }

    [Fact]
    public async Task A_silo_that_stops_does_not_wait_for_a_listing()
    {
        var polling = await StartWithSevenAsync();
        polling.Volume.OnList = static cancellation => Task.Delay(Timeout.Infinite, cancellation);
        await polling.TickAsync();
        var turn = polling.TurnAsync();
        turn.IsCompleted.ShouldBeFalse();

        polling.Stop();
        await turn.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        polling.HasNextTurn.ShouldBeFalse();
        polling.Log.Entries.ShouldHaveSingleItem().ShouldStartWith("Information: The silo stops.");
    }

    /// <summary>The last silo can still store a position when it can no longer start a crumb.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_silo_that_stops_gives_the_page_up_without_a_position(bool startFails)
    {
        var polling = await StartWithSevenAsync();
        var stored = polling.Stored;
        var writes = polling.Calls.Count;
        await polling.TickAsync();
        polling.OnStart = () =>
        {
            if (polling.Started.Count() == 1)
            {
                polling.Stop();
                return startFails ? throw new InvalidOperationException("stopping") : Task.CompletedTask;
            }

            return Task.CompletedTask;
        };

        await polling.TurnAsync();

        polling.Started.ShouldBe(SevenStarts[..(startFails ? 1 : 2)]);
        polling.Stored.ShouldBe(stored);
        polling.Calls.Count.ShouldBe(writes);
        polling.HasNextTurn.ShouldBeFalse();
        polling.Log.Entries.ShouldHaveSingleItem().ShouldStartWith("Information: The silo stops.");
    }

    private static Exception CreateFailure(string failure) => failure switch
    {
        "missing" => new RequestFailedException(404, "container"),
        "bad request" => new RequestFailedException(400, "name"),
        _ => new AggregateException(new RequestFailedException("no connection")),
    };

    private static void ShouldBeAt(TestPolling polling, DateTimeOffset? from, DateTimeOffset until, string token)
    {
        polling.HasNextTurn.ShouldBeTrue();
        polling.Stored.SweptUntil.ShouldBe(from);
        var sweep = polling.Stored.Sweep.ShouldNotBeNull();
        (sweep.Until, sweep.ContinuationToken).ShouldBe((until, token));
        sweep.Prefixes.ShouldBe([string.Empty]);
    }

    private static async Task<TestPolling> StartWithSevenAsync()
    {
        var polling = new TestPolling(On(null));
        await polling.StartAsync();
        polling.Volume.Put(SevenNames);
        polling.Pass(TimeSpan.FromMinutes(10));
        return polling;
    }
}
