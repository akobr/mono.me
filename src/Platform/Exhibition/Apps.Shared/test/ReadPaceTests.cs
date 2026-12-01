using _42.Platform.Exhibition.Apps.Shared.UnitTests.Sample;
using _42.Platform.Exhibition.Apps.Shared.UnitTests.Stage;
using _42.Platform.Exhibition.Apps.Shared.UnitTests.Support;

using Microsoft.Extensions.DependencyInjection;

namespace _42.Platform.Exhibition.Apps.Shared.UnitTests;

// The pace of the reads with a client that polls: an interval counts from the start of a read, and a read is due once
// nine tenths of it have passed. So a client that polls at the pace of the interval gets a read with every poll,
// though a read takes its time and no poll is exactly on time. Found against a real platform: counted from the end of
// a read, a poll every three seconds got a read every six.
public class ReadPaceTests
{
    private const string Configuration = $"/api/tenants/{SampleHost.RocketSkates}/configuration";

    // What a read of the platform takes on the clock of the service: a configuration, and the list of the tenants
    // with its point reads. Each is longer than the tenth of its live interval that a read is due early, so an
    // interval that counted from the end of a read would miss the next poll.
    private static readonly TimeSpan ReadTakes = TimeSpan.FromMilliseconds(400);
    private static readonly TimeSpan ListTakes = TimeSpan.FromMilliseconds(800);

    [Theory]
    [InlineData(3, 2.699, false)]
    [InlineData(3, 2.7, true)]
    [InlineData(5, 4.499, false)]
    [InlineData(5, 4.5, true)]
    [InlineData(30, 26.999, false)]
    [InlineData(30, 27, true)]
    [InlineData(60, 53.999, false)]
    [InlineData(60, 54, true)]
    public void ARead_IsDue_OnceNineTenthsOfItsIntervalHavePassed_SinceTheLastOneStarted(double interval, double passed, bool due)
    {
        var startedAt = ExhibitStage.BaselineNow;

        ReadPace.IsDue(startedAt, TimeSpan.FromSeconds(interval), startedAt + TimeSpan.FromSeconds(passed)).ShouldBe(due);
    }

    [Fact]
    public void TheFirstRead_IsDueAtOnce()
    {
        ReadPace.IsDue(null, TimeSpan.FromHours(1), ExhibitStage.BaselineNow).ShouldBeTrue();
    }

    [Fact]
    public async Task AClientThatPollsEveryThreeSeconds_GetsAReadWithEveryPoll_WhileTheStageIsLive()
    {
        await using var host = await SampleHost.StartAsync(configure: options => options.Settings["Exhibition:Refresh:AlwaysLive"] = "true");

        // Every three seconds, a little early or late, as the timer of a browser is. In milliseconds.
        int[] polls = [0, 3000, 5950, 9000, 11900, 15000, 18050, 21000];

        for (var index = 0; index < polls.Length; index++)
        {
            var at = TimeSpan.FromMilliseconds(polls[index]);
            var answer = await PollConfigurationAsync(host, at);

            ReadsOf(host).ShouldBe(index + 1, $"the poll at {polls[index]} ms");
            answer.Json.GetProperty("readAt").GetDateTimeOffset().ShouldBe(ExhibitStage.BaselineNow + at + ReadTakes);
        }
    }

    [Fact]
    public async Task AClientThatPollsEveryTenSeconds_GetsAReadAtEveryThirdPoll_WhileTheStageIsIdle()
    {
        await using var host = await SampleHost.StartAsync();
        var reads = new List<int>();

        // Every ten seconds, a little early or late. In milliseconds.
        foreach (var poll in new[] { 0, 10000, 20000, 29900, 40000, 50000, 59950 })
        {
            await PollConfigurationAsync(host, TimeSpan.FromMilliseconds(poll));
            reads.Add(ReadsOf(host));
        }

        // At the first poll and then at every third one. Half a minute after a read the next one is due, though that
        // poll comes a moment early and the read before it ended less than half a minute ago.
        reads.ShouldBe([1, 1, 1, 2, 2, 2, 3]);
    }

    [Fact]
    public async Task AClientThatPollsEveryFiveSeconds_GetsTheListReadWithEveryPoll_WhileTheStageIsLive()
    {
        await using var host = await SampleHost.StartAsync(configure: options => options.Settings["Exhibition:Refresh:AlwaysLive"] = "true");
        int[] polls = [0, 5000, 9900, 15000, 20100, 25000];

        for (var index = 0; index < polls.Length; index++)
        {
            var at = TimeSpan.FromMilliseconds(polls[index]);
            var directory = await PollDirectoryAsync(host, at);

            host.Platform.Count(FakeStoryteller.ListRoute).ShouldBe(index + 1, $"the poll at {polls[index]} ms");
            directory.ReadAt.ShouldBe(ExhibitStage.BaselineNow + at + ListTakes);
        }
    }

    // A platform that is away answers a read after the library's retries, ten seconds here. That read is the read of
    // its interval, which counts from its start as every other.
    [Fact]
    public async Task AReadThatFails_IsTheReadOfItsInterval_CountedFromItsStart()
    {
        await using var host = await SampleHost.StartAsync();
        await PollConfigurationAsync(host, TimeSpan.Zero);

        host.Platform.Fail(503, null, (route, _) => route == FakeStoryteller.ResolvedRoute);
        await PollConfigurationAsync(host, TimeSpan.FromSeconds(30), readTakes: TimeSpan.FromSeconds(10));
        ReadsOf(host).ShouldBe(2);

        // Twenty seconds after the start of the failed read, ten after its end: not due.
        var stale = await PollConfigurationAsync(host, TimeSpan.FromSeconds(50));
        stale.Json.GetProperty("stale").GetBoolean().ShouldBeTrue();
        ReadsOf(host).ShouldBe(2);

        await PollConfigurationAsync(host, TimeSpan.FromMilliseconds(56999));
        ReadsOf(host).ShouldBe(2);

        // Twenty-seven seconds after its start: due, and the platform is back.
        host.Platform.Recover();
        var again = await PollConfigurationAsync(host, TimeSpan.FromSeconds(57));

        again.Json.GetProperty("stale").GetBoolean().ShouldBeFalse();
        ReadsOf(host).ShouldBe(3);
    }

    private static int ReadsOf(ExhibitionAppHost host)
    {
        return host.Platform.Count(FakeStoryteller.ResolvedRoute, SampleHost.RocketSkates);
    }

    // One request for the configuration of Rocket Skates at a moment of the clock, counted from the start of the test.
    // When the request starts a read of the platform, that read takes its time on the clock; the helper ends when the
    // read has ended.
    private static async Task<HostAnswer> PollConfigurationAsync(ExhibitionAppHost host, TimeSpan at, TimeSpan? readTakes = null)
    {
        host.Advance(ExhibitStage.BaselineNow + at - host.Clock.GetUtcNow());
        host.Platform.Hold(FakeStoryteller.ResolvedRoute);

        var poll = host.GetAsync(Configuration);
        await TakeTimeAsync(host, poll, readTakes ?? ReadTakes);
        var answer = await poll;

        await host.Services.GetRequiredService<ConfigurationSnapshots>().ReadingOf(SampleHost.RocketSkates);
        return answer;
    }

    // The same for the directory, whose read is held at its list.
    private static async Task<DirectorySnapshot> PollDirectoryAsync(ExhibitionAppHost host, TimeSpan at)
    {
        var directory = host.Services.GetRequiredService<TenantDirectory>();

        host.Advance(ExhibitStage.BaselineNow + at - host.Clock.GetUtcNow());
        host.Platform.Hold(FakeStoryteller.ListRoute);

        var poll = directory.GetAsync(TestContext.Current.CancellationToken);
        await TakeTimeAsync(host, poll, ListTakes);
        var snapshot = await poll;

        await directory.Reading;
        return snapshot;
    }

    // Waits until the poll has a read held at the platform or is answered without one. A held read gets its time on
    // the clock and is let go.
    private static async Task TakeTimeAsync(ExhibitionAppHost host, Task poll, TimeSpan readTakes)
    {
        while (host.Platform.Held == 0 && !poll.IsCompleted)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(5), TestContext.Current.CancellationToken);
        }

        if (host.Platform.Held > 0)
        {
            host.Advance(readTakes);
        }

        host.Platform.Release();
    }
}
