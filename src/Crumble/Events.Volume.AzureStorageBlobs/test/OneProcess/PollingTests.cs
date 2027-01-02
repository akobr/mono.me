using System.Diagnostics;
using _42.Crumble.Testing;
using Azure;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Shouldly;
using Xunit;
using static _42.Crumble.Events.Volume.AzureStorageBlobs.UnitTests.TestApplication;

namespace _42.Crumble.Events.Volume.AzureStorageBlobs.UnitTests;

/// <summary>When a host of one process sweeps its volumes, and what it does when the storage fails.</summary>
public class PollingTests
{
    private const string PositionWarning = "Warning: Unable to read or write the position of the volume 'documents', which is in the container 'crumble-volume-events'";

    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(10);

    private static readonly TimeSpan Second = TimeSpan.FromSeconds(1);

    private static readonly string[] SevenNames = ["1", "2", "3", "4", "5", "6", "7"];

    private static readonly string[] SevenStarts = [.. SevenNames.Select(static name => $"crumb {name}")];

    [Fact]
    public async Task The_first_start_writes_its_time_and_what_is_there_is_not_new()
    {
        await using var application = new TestApplication(On("documents"));
        application.Volume.Put("old");
        application.Pass(TimeSpan.FromMilliseconds(1_700));

        (await application.StartAndWaitAsync()).ShouldBe(Interval);

        application.Stored.ShouldBe("""{"sweptUntil":"2000-01-01T00:00:01+00:00","sweep":null}""");
        application.Volume.Put("new");
        await application.PassAndSweepAsync();
        await application.PassAndSweepAsync();
        application.Started.ShouldBe(["crumb new"]);
        application.Log.Entries.ShouldNotContain(static entry => entry.StartsWith("Warning"));
    }

    /// <summary>
    /// A sweep that finds a position in the future goes back by the settling time. And what comes right after the start would be
    /// older than such a position.
    /// </summary>
    [Theory]
    [InlineData(1, false)]
    [InlineData(1, true)]
    [InlineData(600, false)]
    [InlineData(600, true)]
    public async Task A_clock_that_is_ahead_of_the_storage_does_not_move_the_begin(int interval, bool isLost)
    {
        await using var application = new TestApplication(On("documents"));
        application.Change(settings => settings.PoolingInterval = interval * Second);

        if (isLost)
        {
            await application.StartAndWaitAsync();
            await application.StopAsync();
            application.Positions.Blobs["shop/documents.json"] = string.Empty;
        }

        application.Volume.Put("old");
        application.Pass(5 * Second);
        application.Clock.AdjustTime(application.Clock.GetUtcNow() + (3 * Second));

        await application.StartAndWaitAsync();
        application.Volume.Put("new");

        // at a time of the storage where its clock is not yet at the time that the application had
        await application.StopAsync();
        application.Pass(Second);
        await application.StartAndWaitAsync();

        for (var time = TimeSpan.Zero; time < Interval; time += interval * Second)
        {
            application.Pass(interval * Second);
            await application.Clock.NextWaitAsync();
        }

        application.Started.ShouldBe(["crumb new"]);
        application.Log.Entries.ShouldNotContain(static entry => entry.Contains("A clock was wrong."));
    }

    [Fact]
    public async Task What_came_while_the_application_was_stopped_starts_at_the_next_start()
    {
        await using var application = new TestApplication(On("documents"));
        await application.StartAndWaitAsync();
        await application.StopAsync();
        application.Volume.Put("between");
        application.Pass(TimeSpan.FromDays(3));

        (await application.StartAndWaitAsync()).ShouldBe(Interval);

        application.Started.ShouldBe(["crumb between"]);
    }

    [Fact]
    public async Task A_sweep_goes_on_at_its_next_page_after_a_stop()
    {
        await using var application = await StartWithSevenAsync();
        var asked = new TaskCompletionSource();
        application.Volume.OnList = cancellation =>
        {
            if (application.Volume.Pages.Count < 2)
            {
                return Task.CompletedTask;
            }

            asked.TrySetResult();
            return Task.Delay(Timeout.Infinite, cancellation);
        };
        application.Pass(Interval);
        await asked.Task;
        await application.StopAsync();
        application.Started.ShouldBe(SevenStarts[..3]);

        application.Volume.OnList = static _ => Task.CompletedTask;
        await application.StartAndWaitAsync();

        application.Started.ShouldBe(SevenStarts);
        application.Volume.Pages.Select(static page => page.Token).ShouldBe([null, "4", "4", "7"]);
    }

    [Fact]
    public async Task The_interval_counts_from_the_begin_of_a_sweep()
    {
        await using var application = new TestApplication(On("documents"));
        await application.StartAndWaitAsync();
        application.Volume.Put("a");
        application.OnStart = _ => PassDuringASweep(application, TimeSpan.FromMinutes(4));

        (await application.PassAndSweepAsync()).ShouldBe(TimeSpan.FromMinutes(6));
    }

    [Fact]
    public async Task After_a_sweep_that_takes_longer_than_the_interval_the_next_one_comes_at_once()
    {
        await using var application = new TestApplication(On("documents"));
        await application.StartAndWaitAsync();
        application.Volume.Put("a");
        application.OnStart = _ => PassDuringASweep(application, TimeSpan.FromMinutes(11));

        (await application.PassAndSweepAsync()).ShouldBe(Interval);

        application.Volume.Pages.Count.ShouldBe(2);
    }

    /// <summary>One delay has 49 days at most.</summary>
    [Fact]
    public async Task An_interval_can_be_longer_than_a_delay()
    {
        await using var application = new TestApplication(On("documents"));
        application.Change(static settings => settings.PoolingInterval = TimeSpan.FromDays(60));
        await application.StartAndWaitAsync();

        for (var day = 1; day < 60; day++)
        {
            application.Pass(TimeSpan.FromDays(1));
            await application.Clock.NextWaitAsync();
        }

        application.Volume.Pages.ShouldBeEmpty();
        application.Pass(TimeSpan.FromDays(1));
        await application.Clock.NextWaitAsync();
        application.Volume.Pages.Count.ShouldBe(1);
    }

    [Fact]
    public async Task Changed_settings_count_from_the_next_sweep_and_wrong_ones_do_not_end_the_polling()
    {
        await using var application = new TestApplication(On("documents"));
        await application.StartAndWaitAsync();

        application.Change(static settings => settings.PoolingInterval = TimeSpan.FromMinutes(2));
        (await application.PassAndSweepAsync()).ShouldBe(TimeSpan.FromMinutes(2));

        application.Change(static settings => settings.PoolingInterval = TimeSpan.Zero);
        (await application.PassAndSweepAsync()).ShouldBe(TimeSpan.FromMinutes(2));
        application.Log.Entries.Last().ShouldStartWith("Warning: Unable to finish a page of the volume 'documents'.");

        application.Change(static settings => settings.PoolingInterval = TimeSpan.FromMinutes(3));
        application.Volume.Put("a");
        (await application.PassAndSweepAsync()).ShouldBe(TimeSpan.FromMinutes(3));
        application.Started.ShouldBe(["crumb a"]);
    }

    [Fact]
    public async Task A_volume_that_does_not_answer_does_not_hold_up_another_one()
    {
        await using var application = new TestApplication(On("documents"), On("invoices", crumb: "other"));
        var invoices = new TestVolume("invoices");
        Mock.Get(application.Volume.Client).Setup(static it => it.GetBlobContainerClient("invoices")).Returns(invoices.Client.GetBlobContainerClient("invoices"));
        await application.StartAndWaitAsync();
        await application.Clock.NextWaitAsync();
        application.Positions.Blobs.Keys.ShouldBe(["shop/documents.json", "shop/invoices.json"], ignoreOrder: true);
        var answer = new TaskCompletionSource();
        application.Volume.OnList = _ => answer.Task;

        foreach (var name in new[] { "a", "b" })
        {
            invoices.Put(name);
            invoices.Clock.Advance(Interval);
            await application.PassAndSweepAsync();
        }

        application.Started.ShouldBe(["other a", "other b"]);
        answer.SetResult();
    }

    /// <summary>A storage that is away at the start says nothing about the position, and the application needs it only for its events.</summary>
    [Fact]
    public async Task A_first_start_without_an_answer_of_the_storage_is_made_up_for_later()
    {
        await using var application = new TestApplication(On("documents"));
        application.Volume.Put("old");
        application.Pass(Second);
        application.Positions.OnRead = static _ => throw new AggregateException(new RequestFailedException("no connection"));

        (await application.StartAndWaitAsync()).ShouldBe(Interval);
        application.Log.Entries.ShouldHaveSingleItem().ShouldStartWith(PositionWarning);
        application.Stored.ShouldBeNull();
        application.Volume.Put("new");
        await application.PassAndSweepAsync();
        application.Stored.ShouldBeNull();

        application.Positions.OnRead = static _ => Task.CompletedTask;
        await application.PassAndSweepAsync();

        application.Started.ShouldBe(["crumb new"]);
    }

    /// <summary>Somebody would look for a right that the application has.</summary>
    [Fact]
    public async Task A_setting_that_cannot_be_read_is_no_failure_of_the_position()
    {
        await using var application = new TestApplication(On("documents"));
        application.Positions.OnRead = static _ => throw new RequestFailedException(503, "busy");
        await application.StartAndWaitAsync();
        application.Positions.OnRead = static _ => Task.CompletedTask;

        application.Change(static _ => throw new InvalidOperationException("no time"));
        await application.PassAndSweepAsync();

        application.Log.Entries.First().ShouldStartWith(PositionWarning);
        application.Log.Entries.Last().ShouldStartWith("Warning: Unable to finish a page of the volume 'documents'.");
    }

    [Fact]
    public async Task A_later_start_without_an_answer_of_the_storage_is_no_first_one()
    {
        await using var application = new TestApplication(On("documents"));
        await application.StartAndWaitAsync();
        await application.StopAsync();
        application.Volume.Put("between");
        application.Pass(TimeSpan.FromHours(1));

        application.Positions.OnRead = static _ => throw new RequestFailedException(503, "busy");
        await application.StartAndWaitAsync();
        application.Started.ShouldBeEmpty();
        application.Positions.OnRead = static _ => Task.CompletedTask;
        await application.PassAndSweepAsync();

        application.Started.ShouldBe(["crumb between"]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("half of a {")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("""{"sweptUntil":"2000-01-01T00:00:00+00:00","sweep":{"prefixes":[""],"continuationToken":null}}""")]
    [InlineData("""{"sweptUntil":"2000-01-01T00:00:00+00:00","sweep":{"until":"2000-01-01T00:10:00+00:00","prefixes":[],"continuationToken":null}}""")]
    public async Task A_position_that_cannot_be_read_is_lost_and_the_volume_begins_now(string content)
    {
        await using var application = new TestApplication(On("documents"));
        await application.StartAndWaitAsync();
        await application.StopAsync();
        application.Volume.Put("lost");
        application.Pass(TimeSpan.FromMinutes(5));
        application.Positions.Blobs["shop/documents.json"] = content;

        await application.StartAndWaitAsync();

        application.Log.Entries.ShouldBe(["Warning: The state of the volume 'documents' is lost. Its crumbs start for the entities from now on."]);
        application.Stored.ShouldBe("""{"sweptUntil":"2000-01-01T00:05:00+00:00","sweep":null}""");
        application.Volume.Put("new");
        await application.PassAndSweepAsync();
        application.Started.ShouldBe(["crumb new"]);
    }

    [Fact]
    public async Task A_volume_without_its_container_is_listed_again_at_each_interval()
    {
        await using var application = new TestApplication(On("documents"));
        await application.StartAndWaitAsync();
        var stored = application.Stored;
        application.Volume.OnList = static _ => throw new RequestFailedException(404, "container", "ContainerNotFound", null);

        for (var sweep = 1; sweep < 4; sweep++)
        {
            (await application.PassAndSweepAsync()).ShouldBe(Interval);
            application.Log.Entries.Count().ShouldBe(sweep);
            application.Log.Entries.Last().ShouldStartWith("Warning: Unable to finish a page of the volume 'documents'.");
        }

        application.Stored.ShouldBe(stored);
        application.Volume.OnList = static _ => Task.CompletedTask;
        application.Volume.Put("a");
        await application.PassAndSweepAsync();
        application.Started.ShouldBe(["crumb a"]);
    }

    /// <summary>However long the storage is away, the crumbs of the page must not start at each interval.</summary>
    [Fact]
    public async Task A_position_that_cannot_be_written_holds_the_sweep()
    {
        await using var application = await StartWithSevenAsync();
        application.Positions.OnWrite = static _ => throw new RequestFailedException(503, "busy");

        await application.PassAndSweepAsync();
        await application.PassAndSweepAsync();
        application.Started.ShouldBe(SevenStarts[..3]);
        application.Log.Entries.Count().ShouldBe(2);
        application.Log.Entries.ShouldAllBe(static entry => entry.StartsWith(PositionWarning));

        application.Positions.OnWrite = static _ => Task.CompletedTask;
        await application.PassAndSweepAsync();
        application.Started.ShouldBe(SevenStarts);
    }

    /// <summary>The client of Azure would wait ten minutes.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_position_that_hangs_is_given_up_after_a_minute(bool atTheRead)
    {
        await using var application = new TestApplication(On("documents"));
        var asked = new TaskCompletionSource();
        Func<CancellationToken, Task> hang = cancellation =>
        {
            asked.TrySetResult();
            return Task.Delay(Timeout.Infinite, cancellation);
        };
        _ = atTheRead ? application.Positions.OnRead = hang : application.Positions.OnWrite = hang;
        await application.StartAsync();
        await asked.Task;

        application.Pass(59 * Second);
        application.Log.Entries.ShouldBeEmpty();
        application.Pass(Second);

        (await application.Clock.NextWaitAsync()).ShouldBe(TimeSpan.FromMinutes(9));
        application.Log.Entries.ShouldHaveSingleItem().ShouldStartWith(PositionWarning);
    }

    /// <summary>The crumbs would otherwise belong to the trace of the start, and see the values of whoever started the application.</summary>
    [Fact]
    public async Task Nothing_flows_from_the_start_of_the_application_into_a_crumb()
    {
        var flowing = new AsyncLocal<string?> { Value = "of the start" };
        var seen = new List<string?>();
        await using var application = new TestApplication(On("documents"));
        application.OnStart = _ =>
        {
            seen.Add(flowing.Value);
            seen.Add(Activity.Current?.OperationName);
            return Task.CompletedTask;
        };

        using (new Activity("start").Start())
        {
            await application.StartAndWaitAsync();
        }

        application.Volume.Put("a");
        await application.PassAndSweepAsync();

        seen.ShouldBe([null, null]);
    }

    [Fact]
    public async Task Each_start_gets_the_services_of_a_scope_of_its_own()
    {
        var resources = new List<Resource>();
        await using var application = new TestApplication(On("documents"));
        application.OnRegister = static services => services.AddScoped<Resource>();
        application.OnStart = services =>
        {
            var resource = services.GetRequiredService<Resource>();
            resource.IsDisposed.ShouldBeFalse();
            resources.Add(resource);
            return Task.CompletedTask;
        };
        await application.StartAndWaitAsync();
        application.Volume.Put("a", "b");

        await application.PassAndSweepAsync();

        application.Started.ShouldBe(["crumb a", "crumb b"]);
        resources.Distinct().Count().ShouldBe(2);
        resources.ShouldAllBe(static resource => resource.IsDisposed);
    }

    private static Task PassDuringASweep(TestApplication application, TimeSpan time)
    {
        application.Pass(time);
        return Task.CompletedTask;
    }

    private static async Task<TestApplication> StartWithSevenAsync()
    {
        var application = new TestApplication(On("documents"));
        await application.StartAndWaitAsync();
        application.Volume.Put(SevenNames);
        return application;
    }

    private sealed class Resource : IDisposable
    {
        public bool IsDisposed { get; private set; }

        public void Dispose() => IsDisposed = true;
    }
}
