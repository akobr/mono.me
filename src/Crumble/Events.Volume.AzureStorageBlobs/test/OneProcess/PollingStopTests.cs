using Shouldly;
using Xunit;
using static _42.Crumble.Events.Volume.AzureStorageBlobs.UnitTests.TestApplication;

namespace _42.Crumble.Events.Volume.AzureStorageBlobs.UnitTests;

/// <summary>A page whose crumbs cannot start any more is given up, before its position is written. So no crumb is lost.</summary>
public class PollingStopTests
{
    private static readonly TimeSpan HostCheck = TimeSpan.FromSeconds(1);

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    private static readonly string[] FourNames = ["1", "2", "3", "4"];

    private static readonly string[] FourStarts = [.. FourNames.Select(static name => $"crumb {name}")];

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task While_the_host_takes_no_calls_nothing_is_asked_and_then_the_polling_begins_by_itself()
    {
        await using var application = new TestApplication(On("documents")) { TakesCalls = false };
        application.Volume.Put("old");
        application.Pass(HostCheck);

        (await application.StartAndWaitAsync()).ShouldBe(HostCheck);
        application.Volume.Put("new");

        for (var second = 0; second < 60; second++)
        {
            application.Pass(HostCheck);
            (await application.Clock.NextWaitAsync()).ShouldBe(HostCheck);
        }

        application.Positions.Reads.ShouldBeEmpty();
        application.Volume.Pages.ShouldBeEmpty();

        application.TakesCalls = true;
        application.Pass(HostCheck);
        (await application.Clock.NextWaitAsync()).ShouldBe(TimeSpan.FromMinutes(10));
        application.Started.ShouldBe(["crumb new"]);
    }

    /// <summary>The host can refuse the start, or take it and stop before the next one.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_page_is_listed_again_when_the_host_takes_calls_again(bool startFails)
    {
        await using var application = await StartWithFourAsync();
        var stored = application.Stored;
        application.OnStart = _ =>
        {
            if (application.Started.Count() == 1)
            {
                application.TakesCalls = false;
                return startFails ? throw new InvalidOperationException("frozen") : Task.CompletedTask;
            }

            return Task.CompletedTask;
        };

        (await application.PassAndSweepAsync()).ShouldBe(HostCheck);
        string[] before = FourStarts[..(startFails ? 1 : 2)];
        application.Started.ShouldBe(before);
        application.Stored.ShouldBe(stored);
        application.Log.Entries.ShouldHaveSingleItem().ShouldStartWith("Information: No crumb can start now. A page of the volume 'documents' is given up");

        application.OnStart = static _ => Task.CompletedTask;
        application.TakesCalls = true;
        application.Pass(HostCheck);
        await application.Clock.NextWaitAsync();
        application.Started.ShouldBe([.. before, .. FourStarts]);
        application.Log.Entries.ShouldNotContain(static entry => entry.StartsWith("Error"));
    }

    [Fact]
    public async Task A_sweep_waits_between_two_pages_while_the_host_takes_no_calls()
    {
        await using var application = await StartWithFourAsync();
        application.OnStart = _ =>
        {
            application.TakesCalls = application.Started.Count() != 2;
            return Task.CompletedTask;
        };

        (await application.PassAndSweepAsync()).ShouldBe(HostCheck);
        application.Volume.Pages.Count.ShouldBe(1);

        application.TakesCalls = true;
        application.Pass(HostCheck);
        await application.Clock.NextWaitAsync();
        application.Started.ShouldBe(FourStarts);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_stop_gives_the_page_up_and_the_next_start_lists_it_again(bool startFails)
    {
        await using var application = await StartWithFourAsync();
        var stored = application.Stored;
        var (arrived, stopping) = (new TaskCompletionSource(), new TaskCompletionSource());
        application.OnStart = async _ =>
        {
            arrived.TrySetResult();
            await stopping.Task;

            if (startFails)
            {
                throw new InvalidOperationException("stopping");
            }
        };
        application.Pass(TimeSpan.FromMinutes(10));
        await arrived.Task.WaitAsync(Patience, Cancellation);

        var stop = application.StopAsync(Cancellation);
        stop.IsCompleted.ShouldBeFalse();
        stopping.SetResult();
        await stop.WaitAsync(Patience, Cancellation);

        string[] before = startFails ? [] : ["crumb 1"];
        application.Started.ShouldBe(before);
        application.Stored.ShouldBe(stored);
        application.Log.Entries.ShouldHaveSingleItem().ShouldStartWith("Information: No crumb can start now.");

        application.OnStart = static _ => Task.CompletedTask;
        await application.StartAndWaitAsync();
        application.Started.ShouldBe([.. before, .. FourStarts]);
    }

    /// <summary>The host stops one service after the other, and another one can wait for its work until the shutdown is over.</summary>
    [Fact]
    public async Task After_the_signal_of_the_stop_no_crumb_starts_and_the_position_stays()
    {
        await using var application = await StartWithFourAsync();
        var stored = application.Stored;

        application.SignalStop();
        application.Pass(TimeSpan.FromMinutes(10));
        await Task.Delay(TimeSpan.FromMilliseconds(200), Cancellation);
        application.Started.ShouldBeEmpty();
        application.Stored.ShouldBe(stored);

        await application.StopAsync(Cancellation);
        await application.StartAndWaitAsync();
        application.Started.ShouldBe(FourStarts);
    }

    [Fact]
    public async Task The_stop_does_not_wait_for_a_listing()
    {
        await using var application = await StartWithFourAsync();
        var asked = new TaskCompletionSource();
        application.Volume.OnList = cancellation =>
        {
            asked.SetResult();
            return Task.Delay(Timeout.Infinite, cancellation);
        };
        application.Pass(TimeSpan.FromMinutes(10));
        await asked.Task.WaitAsync(Patience, Cancellation);

        await application.StopAsync(Cancellation).WaitAsync(Patience, Cancellation);

        application.Log.Entries.ShouldHaveSingleItem().ShouldStartWith("Information: No crumb can start now.");
    }

    [Fact]
    public async Task A_dispose_without_a_stop_ends_the_polling()
    {
        await using var application = await StartWithFourAsync();
        var (asked, cancelled) = (new TaskCompletionSource(), new TaskCompletionSource());
        application.Volume.OnList = async cancellation =>
        {
            await using var registration = cancellation.Register(cancelled.SetResult);
            asked.SetResult();
            await Task.Delay(Timeout.Infinite, cancellation);
        };
        application.Pass(TimeSpan.FromMinutes(10));
        await asked.Task.WaitAsync(Patience, Cancellation);

        application.DisposeWithoutStop();

        await cancelled.Task.WaitAsync(Patience, Cancellation);
        application.Started.ShouldBeEmpty();
    }

    /// <summary>The crumbs of the page have started, and without the position they would start again.</summary>
    [Fact]
    public async Task The_stop_waits_for_the_position_of_a_page_whose_crumbs_have_started()
    {
        await using var application = await StartWithFourAsync();
        var (asked, answer) = (new TaskCompletionSource(), new TaskCompletionSource());
        application.Positions.OnWrite = cancellation =>
        {
            asked.TrySetResult();
            return answer.Task.WaitAsync(cancellation);
        };
        application.Pass(TimeSpan.FromMinutes(10));
        await asked.Task.WaitAsync(Patience, Cancellation);

        var stop = application.StopAsync(Cancellation);
        await Task.Delay(TimeSpan.FromMilliseconds(100), Cancellation);
        stop.IsCompleted.ShouldBeFalse();
        answer.SetResult();
        await stop.WaitAsync(Patience, Cancellation);

        application.Started.ShouldBe(FourStarts[..3]);
        await application.StartAndWaitAsync();
        application.Started.ShouldBe(FourStarts);
        application.Log.Entries.ShouldNotContain(static entry => entry.StartsWith("Warning"));
    }

    [Fact]
    public async Task The_stop_waits_only_as_long_as_it_may()
    {
        await using var application = await StartWithFourAsync();
        var (asked, answer) = (new TaskCompletionSource(), new TaskCompletionSource());
        application.Positions.OnWrite = _ =>
        {
            asked.TrySetResult();
            return answer.Task;
        };
        application.Pass(TimeSpan.FromMinutes(10));
        await asked.Task.WaitAsync(Patience, Cancellation);

        using var limit = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));
        await application.StopAsync(limit.Token).WaitAsync(Patience, Cancellation);

        application.Log.Entries.ShouldHaveSingleItem().ShouldStartWith("Warning: The application stops although 1 volumes still have a page that has not ended.");
        answer.SetResult();
    }

    private static async Task<TestApplication> StartWithFourAsync()
    {
        var application = new TestApplication(On("documents"));
        await application.StartAndWaitAsync();
        application.Volume.Put(FourNames);
        return application;
    }
}
