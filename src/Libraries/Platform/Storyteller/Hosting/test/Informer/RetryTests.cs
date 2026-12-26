using System.Net;
using _42.Platform.Storyteller.Sdk.Configuring;
using _42.Platform.Storyteller.Sdk.Resilience;
using Microsoft.Extensions.DependencyInjection;

namespace _42.Platform.Storyteller.Sdk.Hosting.UnitTests.Informer;

// When the two watches of the catalogs poll again after a failure, with the default interval of 2 minutes. The jitter's r
// is 0 unless a test sets it, so a normal delay is 108 s, and a retry comes exactly at its step.
public sealed class RetryTests : IDisposable
{
    private static readonly TimeSpan Normal = TimeSpan.FromSeconds(108);

    private readonly HostingFixture _fixture = new();
    private readonly FakeCatalog _catalog;
    private double _random;

    public RetryTests()
    {
        _catalog = new FakeCatalog(_fixture);
        _catalog.Subscribe("northwind");
    }

    public enum Watch
    {
        Executions = 0,
        Descendants,
    }

    [Theory]
    [InlineData(Watch.Executions, 0.0, 108)]
    [InlineData(Watch.Executions, 1.0, 132)]
    [InlineData(Watch.Descendants, 0.0, 108)]
    [InlineData(Watch.Descendants, 1.0, 132)]
    public async Task WithoutAnInterval_AWatchPollsEveryTwoMinutes(Watch watch, double random, int seconds)
    {
        _random = random;
        await using var probe = Start(watch);
        (await probe.FirstPollAsync()).Count.ShouldBe(1);

        await ShouldPollNextAfterAsync(probe, TimeSpan.FromSeconds(seconds));
        await ShouldPollNextAfterAsync(probe, TimeSpan.FromSeconds(seconds));
    }

    [Theory]
    [InlineData(Watch.Executions)]
    [InlineData(Watch.Descendants)]
    public async Task AFailedPoll_IsRepeatedAfter15_30And60Seconds_ThenAtTheInterval(Watch watch)
    {
        await using var probe = Start(watch);
        await probe.FirstPollAsync();
        _catalog.FailPage("executions", null, HttpStatusCode.ServiceUnavailable);
        await ShouldPollNextAfterAsync(probe, Normal);

        await ShouldPollNextAfterAsync(probe, TimeSpan.FromSeconds(15));
        await ShouldPollNextAfterAsync(probe, TimeSpan.FromSeconds(15));
        await ShouldPollNextAfterAsync(probe, TimeSpan.FromSeconds(30));
        await ShouldPollNextAfterAsync(probe, Normal);

        _catalog.Heal();
        await ShouldPollNextAfterAsync(probe, Normal);
        await ShouldPollNextAfterAsync(probe, Normal);
    }

    [Theory]
    [InlineData(Watch.Executions, HttpStatusCode.Forbidden)]
    [InlineData(Watch.Executions, HttpStatusCode.Unauthorized)]
    [InlineData(Watch.Descendants, HttpStatusCode.Forbidden)]
    [InlineData(Watch.Descendants, HttpStatusCode.Unauthorized)]
    public async Task ADefinitiveFailure_KeepsTheInterval(Watch watch, HttpStatusCode status)
    {
        await using var probe = Start(watch);
        await probe.FirstPollAsync();
        _catalog.FailPage("executions", null, status);

        await ShouldPollNextAfterAsync(probe, Normal);
        await ShouldPollNextAfterAsync(probe, Normal);
    }

    // The poll completes: the other annotations are reported, and only the schedule knows of the failure.
    [Theory]
    [InlineData(Watch.Executions)]
    [InlineData(Watch.Descendants)]
    public async Task ASingleAnnotationThatFails_BringsTheNextPollForward_AndTheOthersAreReported(Watch watch)
    {
        _catalog.Subscribe("contoso");
        _catalog.Fail(FakeCatalog.ExecutionKey("contoso"), HttpStatusCode.ServiceUnavailable);
        await using var probe = Start(watch);
        (await probe.FirstPollAsync()).Count.ShouldBe(1);
        _catalog.Heal();

        (await ShouldPollNextAfterAsync(probe, TimeSpan.FromSeconds(15))).Count.ShouldBe(1);

        await ShouldPollNextAfterAsync(probe, Normal);
    }

    // It was listed, and is gone when it is read.
    [Theory]
    [InlineData(Watch.Executions)]
    [InlineData(Watch.Descendants)]
    public async Task ASingleAnnotationThatIsGone_KeepsTheInterval(Watch watch)
    {
        _catalog.Subscribe("contoso");
        _catalog.Fail(FakeCatalog.ExecutionKey("contoso"), HttpStatusCode.NotFound);
        await using var probe = Start(watch);
        (await probe.FirstPollAsync()).Count.ShouldBe(1);

        await ShouldPollNextAfterAsync(probe, Normal);
    }

    [Theory]
    [InlineData(Watch.Executions)]
    [InlineData(Watch.Descendants)]
    public async Task TheNextPoll_WaitsForTheRetryAfter(Watch watch)
    {
        await using var probe = Start(watch);
        await probe.FirstPollAsync();
        _fixture.Http.Respond(HttpStatusCode.TooManyRequests, null, ("Retry-After", "300"));

        await ShouldPollNextAfterAsync(probe, Normal);
        await ShouldPollNextAfterAsync(probe, TimeSpan.FromSeconds(300));
    }

    // The annotation reads, but its subject does not: whether the ancestors are active is not known, so nothing is reported.
    [Fact]
    public async Task AnAncestorThatFails_BringsTheNextPollForward()
    {
        var target = StorytellerTarget.ExecutionsOf(FakeCatalog.ResponsibilityKey).RequiringActiveAncestors();
        _catalog.PutWithAncestors(FakeCatalog.ExecutionKey("northwind"));
        _catalog.Fail("sbt.northwind", HttpStatusCode.ServiceUnavailable);
        await using var probe = new PollProbe<string>(
            BuildServices().GetRequiredService<IStorytellerCatalog>().WatchAsync(target).Select(change => change.Annotation.Key),
            _fixture.Time);
        (await probe.FirstPollAsync()).ShouldBeEmpty();
        _catalog.Heal();

        (await ShouldPollNextAfterAsync(probe, TimeSpan.FromSeconds(15))).Count.ShouldBe(1);

        await ShouldPollNextAfterAsync(probe, Normal);
    }

    // The documents and the annotations are read over transports of their own, with one credential. The watch waits already
    // when the other read gets the header.
    [Theory]
    [InlineData(Watch.Executions)]
    [InlineData(Watch.Descendants)]
    public async Task TheRetryAfterOfAnotherRead_HoldsBackThePolls(Watch watch)
    {
        var services = BuildServices();
        await using var probe = Start(watch, services);
        await probe.FirstPollAsync();
        _fixture.Http.Respond(HttpStatusCode.TooManyRequests, null, ("Retry-After", "300"));
        await Should.ThrowAsync<StorytellerConfigurationException>(
            () => services.GetRequiredService<IStorytellerDocuments>().GetAsync(FakeCatalog.ExecutionKey("northwind"), TestContext.Current.CancellationToken));

        // At its time the loop only arms the timer of the rest of the pause.
        var polls = _catalog.Lists("executions").Count;
        await probe.NextPollAsync(Normal);
        _catalog.Lists("executions").Count.ShouldBe(polls);

        await ShouldPollNextAfterAsync(probe, TimeSpan.FromSeconds(300) - Normal);
        await ShouldPollNextAfterAsync(probe, Normal);
    }

    // Two failed polls must not open the circuit of the default options, or it refuses the retry after 30 seconds. The reads
    // of the start leave its sampling window first, as they have long left it when a running worker loses its platform.
    [Theory]
    [InlineData(Watch.Executions)]
    [InlineData(Watch.Descendants)]
    public async Task AnOutageOf30Seconds_IsOverWithTheSecondRetry(Watch watch)
    {
        var sampling = TimeSpan.FromSeconds(1);
        var services = _fixture.BuildServices(options =>
        {
            options.NextRandom = () => _random;
            options.Resilience = new StorytellerResilienceOptions { BaseDelay = TimeSpan.Zero, MaxRetryAttempts = 0, SamplingDuration = sampling };
        });
        await using var probe = Start(watch, services);
        await probe.FirstPollAsync();
        await Task.Delay(sampling * 1.1, TestContext.Current.CancellationToken);

        foreach (var list in new[] { "executions", "usages" })
        {
            _catalog.FailPage(list, null, HttpStatusCode.ServiceUnavailable);
        }

        await ShouldPollNextAfterAsync(probe, Normal);
        await ShouldPollNextAfterAsync(probe, TimeSpan.FromSeconds(15));
        _catalog.Heal();
        _catalog.Subscribe("contoso");

        (await ShouldPollNextAfterAsync(probe, TimeSpan.FromSeconds(15))).Count.ShouldBe(1);
    }

    // So a failed poll is one failure for the circuit, and its first call after a break goes alone.
    [Fact]
    public async Task TheUsagesAreListed_OnlyAfterTheExecutions()
    {
        await using var probe = Start(Watch.Executions);
        await probe.FirstPollAsync();
        _catalog.FailPage("executions", null, HttpStatusCode.ServiceUnavailable);
        var usages = _catalog.Lists("usages").Count;

        await ShouldPollNextAfterAsync(probe, Normal);
        _catalog.Lists("usages").Count.ShouldBe(usages);

        _catalog.Heal();
        await ShouldPollNextAfterAsync(probe, TimeSpan.FromSeconds(15));
        _catalog.Lists("usages").Count.ShouldBe(usages + 1);
    }

    public void Dispose()
    {
        _fixture.Dispose();
    }

    private ServiceProvider BuildServices()
    {
        return _fixture.BuildServices(options => options.NextRandom = () => _random);
    }

    private PollProbe<string> Start(Watch watch, ServiceProvider? services = null)
    {
        services ??= BuildServices();

        return new PollProbe<string>(
            watch == Watch.Executions
                ? services.GetRequiredService<ISubscriptionCatalog>()
                    .WatchExecutionsAsync(FakeCatalog.Responsibility, FakeCatalog.Context)
                    .Select(change => change.Execution.Key)
                : services.GetRequiredService<IStorytellerCatalog>()
                    .WatchAsync(StorytellerTarget.ExecutionsOf(FakeCatalog.ResponsibilityKey))
                    .Select(change => change.Annotation.Key),
            _fixture.Time);
    }

    // Nothing is listed a millisecond before, and one poll starts then. Returns what it yielded.
    private async Task<IReadOnlyList<string>> ShouldPollNextAfterAsync(PollProbe<string> probe, TimeSpan delay)
    {
        var polls = _catalog.Lists("executions").Count;
        var timers = (_fixture.Time.Created, _fixture.Time.Active);

        // The fake clock fires a due timer within Advance, and the delay disposes its timer when it fires.
        _fixture.Time.Advance(delay - TimeSpan.FromMilliseconds(1));
        (_fixture.Time.Created, _fixture.Time.Active).ShouldBe(timers);
        _catalog.Lists("executions").Count.ShouldBe(polls);

        var items = await probe.NextPollAsync(TimeSpan.FromMilliseconds(1));
        _catalog.Lists("executions").Count.ShouldBe(polls + 1);
        return items;
    }
}
