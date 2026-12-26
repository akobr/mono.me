using System.Diagnostics;
using System.Net;
using _42.Platform.Storyteller.Sdk.Configuring;
using _42.Platform.Storyteller.Sdk.Hosting.UnitTests.Informer;
using _42.Platform.Storyteller.Sdk.Resilience;
using Microsoft.Extensions.DependencyInjection;

namespace _42.Platform.Storyteller.Sdk.Hosting.UnitTests.Subscriptions;

// When the subscriptions poll again after a failure, of the poll or of a document, with the default interval of 2 minutes.
// The jitter's r is 0, so a normal delay is 108 s, and a retry comes exactly at its step.
public sealed class RetryTests : IDisposable
{
    private static readonly TimeSpan Normal = TimeSpan.FromSeconds(108);

    private readonly HostingFixture _fixture = new();
    private readonly FakeCatalog _catalog;
    private readonly FakeConfigurations _configurations;

    public RetryTests()
    {
        _catalog = new FakeCatalog(_fixture);
        _configurations = new FakeConfigurations(_fixture);
    }

    [Fact]
    public async Task WithoutAnInterval_TheSubscriptionsPollEveryTwoMinutes()
    {
        Subscribe("northwind");
        await using var harness = Start();
        await harness.StartAndPollAsync();

        new StorytellerSubscriptionOptions().PollInterval.ShouldBe(TimeSpan.FromMinutes(2));
        await ShouldPollNextAfterAsync(harness, Normal);
        await ShouldPollNextAfterAsync(harness, Normal);
    }

    // The poll itself completed, so the subscriptions are ready and its status is good.
    [Fact]
    public async Task ADocumentThatFails_BringsTheNextPollForward()
    {
        Subscribe("northwind");
        Subscribe("contoso");
        _configurations.Fail(Execution("contoso"), HttpStatusCode.ServiceUnavailable);
        await using var harness = Start();
        await harness.StartAndPollAsync();
        harness.Subscriptions.Status.IsReady.ShouldBeTrue();
        harness.Subscriptions.Status.LastPollError.ShouldBeNull();
        harness.Subscriptions.Status.Pending.Count.ShouldBe(1);
        _configurations.Heal(Execution("contoso"));

        await ShouldPollNextAfterAsync(harness, TimeSpan.FromSeconds(15));

        harness.Subscriptions.Find("contoso").ShouldNotBeNull();
        await ShouldPollNextAfterAsync(harness, Normal);
    }

    // The steps belong to the loop: one tenant that fails for hours costs a minute of retries.
    [Fact]
    public async Task ADocumentThatKeepsFailing_IsReadAtTheIntervalAfterAMinute()
    {
        Subscribe("northwind");
        Subscribe("contoso");
        _configurations.Fail(Execution("contoso"), HttpStatusCode.ServiceUnavailable);
        await using var harness = Start();
        await harness.StartAndPollAsync();

        await ShouldPollNextAfterAsync(harness, TimeSpan.FromSeconds(15));
        await ShouldPollNextAfterAsync(harness, TimeSpan.FromSeconds(15));
        await ShouldPollNextAfterAsync(harness, TimeSpan.FromSeconds(30));
        await ShouldPollNextAfterAsync(harness, Normal);
        await ShouldPollNextAfterAsync(harness, Normal);
    }

    [Fact]
    public async Task ADocumentThatFailsForGood_KeepsTheInterval()
    {
        Subscribe("northwind");
        _configurations.Fail(Execution("northwind"), HttpStatusCode.NotFound, """{ "Message": "No configuration.", "ErrorCode": "ConfigurationNotFound" }""");
        await using var harness = Start();
        await harness.StartAndPollAsync();

        await ShouldPollNextAfterAsync(harness, Normal);
    }

    // The failures of a, b and c open the circuit of the documents, which refuses the rest. After its break, the first read
    // of the next poll decides whether it closes: one of d, that was only refused. The read of a, which keeps failing, would
    // open it for the others again, in every poll. A poll within the break, which it refuses as a whole, changes nothing.
    [Theory]
    [InlineData(false, 500)]
    [InlineData(true, 2000)]
    public async Task AfterAnOutage_ATenantThatKeepsFailing_DoesNotDecideAboutTheCircuit(bool hasPollWithinTheBreak, int breakMilliseconds)
    {
        var breakDuration = TimeSpan.FromMilliseconds(breakMilliseconds);
        SubscribeFailing("a", "b", "c", "d", "e", "f");
        await using var harness = StartWithCircuit(breakDuration);
        await harness.StartAndPollAsync();
        harness.Subscriptions.Status.Pending.Count.ShouldBe(6);

        if (hasPollWithinTheBreak)
        {
            await ShouldPollNextAfterAsync(harness, TimeSpan.FromSeconds(15));
        }

        _configurations.AllReads().Count.ShouldBe(3);
        Heal("b", "c", "d", "e", "f");

        await WaitForTheEndOfTheBreakAsync(breakDuration);
        await ShouldPollNextAfterAsync(harness, TimeSpan.FromSeconds(15));

        _configurations.AllReads()[3].Uri.AbsolutePath.ShouldEndWith($"{Execution("d")}/resolved");
        harness.Subscriptions.GetAll().Select(subscription => subscription.Subject).ShouldBe(["b", "c", "d", "e", "f"]);
        harness.Subscriptions.Status.Pending.ShouldHaveSingleItem().Key.ShouldBe(FakeCatalog.Full(Execution("a")));
    }

    // Every tenant failed for real, so the first one decides, and it keeps failing: next time it is another one's turn.
    [Fact]
    public async Task AfterAnOutage_TheTenantsTakeTurns_UntilOneReadsWell()
    {
        var breakDuration = TimeSpan.FromMilliseconds(500);
        SubscribeFailing("a", "b", "c");
        await using var harness = StartWithCircuit(breakDuration);
        await harness.StartAndPollAsync();
        _configurations.AllReads().Count.ShouldBe(3);
        Heal("b", "c");

        await WaitForTheEndOfTheBreakAsync(breakDuration);
        await ShouldPollNextAfterAsync(harness, TimeSpan.FromSeconds(15));
        _configurations.Reads(Execution("a")).Count.ShouldBe(2);
        _configurations.AllReads().Count.ShouldBe(4);

        await WaitForTheEndOfTheBreakAsync(breakDuration);
        await ShouldPollNextAfterAsync(harness, TimeSpan.FromSeconds(15));

        _configurations.AllReads()[4].Uri.AbsolutePath.ShouldEndWith($"{Execution("b")}/resolved");
        harness.Subscriptions.GetAll().Select(subscription => subscription.Subject).ShouldBe(["b", "c"]);
    }

    // As a circuit whose break is over takes one read and refuses the ones next to it.
    [Fact]
    public async Task OnlyAfterAFailure_OneDocumentGoesAlone()
    {
        Subscribe("a");
        Subscribe("b");
        Subscribe("c");
        _configurations.Fail(Execution("a"), HttpStatusCode.ServiceUnavailable);
        _configurations.Hold();
        await using var harness = Start();
        var polled = harness.StartAndPollAsync();
        await WaitForHeldAsync(3);
        _configurations.Release();
        await polled;
        _configurations.Hold();

        polled = harness.NextPollAsync(TimeSpan.FromSeconds(15));
        await WaitForHeldAsync(1);
        await Task.Delay(50, TestContext.Current.CancellationToken);

        _configurations.Held.ShouldBe(1);
        _configurations.Release();
        await polled;
        _configurations.AllReads().Count.ShouldBe(6);
    }

    // The acceptance of 424-479: a worker with the default options, whose platform is away for the first 30 seconds. The
    // retries and the circuit of the default resilience options are in place, without their delays. The circuit must not
    // refuse the third poll, neither for a watch of the application that fails next to the subscriptions, nor when only the
    // lists fail and the responsibility reads well.
    [Theory]
    [InlineData(0.0, false, false)]
    [InlineData(0.5, false, false)]
    [InlineData(0.999999, false, false)]
    [InlineData(0.0, false, true)]
    [InlineData(0.999999, false, true)]
    [InlineData(0.0, true, false)]
    [InlineData(0.999999, true, true)]
    public async Task WaitUntilReadyOnStart_SurvivesAnOutageOf30Seconds(double random, bool hasWatch, bool isOfTheListsOnly)
    {
        Subscribe("northwind");
        _catalog.FailPage("executions", null, HttpStatusCode.ServiceUnavailable);

        if (!isOfTheListsOnly)
        {
            _catalog.Fail(FakeCatalog.ResponsibilityKey, HttpStatusCode.ServiceUnavailable);
        }

        await using var harness = Start(
            options => options.WaitUntilReadyOnStart = true,
            new StorytellerResilienceOptions { BaseDelay = TimeSpan.Zero },
            random);
        await using var probe = hasWatch
            ? new PollProbe<StorytellerAnnotationChange<StorytellerExecution>>(
                harness.Services.GetRequiredService<IStorytellerCatalog>().WatchAsync(StorytellerTarget.ExecutionsOf(FakeCatalog.ResponsibilityKey)),
                _fixture.Time)
            : null;
        var loops = hasWatch ? 2 : 1;
        var startedAt = _fixture.Time.GetUtcNow();
        var start = harness.StartAsync();
        var second = TimeSpan.FromSeconds(1);

        for (var elapsed = 1; !start.IsCompleted && elapsed < 60; elapsed++)
        {
            // Back at the 30th second, which this step reaches: without a jitter, that is when the third poll starts.
            if (elapsed == 30)
            {
                _catalog.Heal();
            }

            // A poll that a second starts ends before the next one: it arms the timer of the poll after it.
            await WaitAsync(() => start.IsCompleted || _fixture.Time.Active == loops);
            _fixture.Time.Advance(second);
        }

        await start.WaitAsync(HostingFixture.Patience, TestContext.Current.CancellationToken);
        harness.Subscriptions.Find("northwind").ShouldNotBeNull();
        (_fixture.Time.GetUtcNow() - startedAt).ShouldBeLessThan(new StorytellerSubscriptionOptions().StartTimeout);
    }

    // The same for a worker that runs, with one of its two lists: half of the calls fail. The reads of the start leave the
    // sampling window of the circuit first.
    [Theory]
    [InlineData("executions")]
    [InlineData("usages")]
    public async Task AnOutageOfOneList_IsOverWithTheSecondRetry(string list)
    {
        var sampling = TimeSpan.FromSeconds(1);
        Subscribe("northwind");
        await using var harness = Start(resilience: new StorytellerResilienceOptions { BaseDelay = TimeSpan.Zero, MaxRetryAttempts = 0, SamplingDuration = sampling });
        await harness.StartAndPollAsync();
        await Task.Delay(sampling * 1.1, TestContext.Current.CancellationToken);
        _catalog.FailPage(list, null, HttpStatusCode.ServiceUnavailable);
        await ShouldPollNextAfterAsync(harness, Normal);
        await ShouldPollNextAfterAsync(harness, TimeSpan.FromSeconds(15));
        harness.Subscriptions.Status.LastPollError.ShouldNotBeNull();
        _catalog.Heal();

        await ShouldPollNextAfterAsync(harness, TimeSpan.FromSeconds(15));

        harness.Subscriptions.Status.LastPollError.ShouldBeNull();
    }

    public void Dispose()
    {
        _fixture.Dispose();
    }

    private static string Execution(string subject)
    {
        return FakeCatalog.ExecutionKey(subject);
    }

    private static async Task WaitAsync(Func<bool> isOver)
    {
        var waiting = Stopwatch.StartNew();

        while (!isOver())
        {
            waiting.Elapsed.ShouldBeLessThan(HostingFixture.Patience);
            await Task.Delay(1, TestContext.Current.CancellationToken);
        }
    }

    // The circuit runs on the system clock.
    private static Task WaitForTheEndOfTheBreakAsync(TimeSpan breakDuration)
    {
        return Task.Delay(breakDuration + TimeSpan.FromMilliseconds(100), TestContext.Current.CancellationToken);
    }

    private Task WaitForHeldAsync(int count)
    {
        return WaitAsync(() => _configurations.Held >= count);
    }

    // The documents are read one after the other, and the third failure opens their circuit.
    private SubscriptionsHarness StartWithCircuit(TimeSpan breakDuration)
    {
        return Start(
            options => options.MaxConcurrentReads = 1,
            new StorytellerResilienceOptions { BaseDelay = TimeSpan.Zero, MaxRetryAttempts = 0, MinimumThroughput = 3, BreakDuration = breakDuration });
    }

    // The subscriptions with the default interval, which the harness replaces otherwise.
    private SubscriptionsHarness Start(Action<StorytellerSubscriptionOptions>? configure = null, StorytellerResilienceOptions? resilience = null, double random = 0)
    {
        return new SubscriptionsHarness(
            _fixture,
            options =>
            {
                options.PollInterval = new StorytellerSubscriptionOptions().PollInterval;
                configure?.Invoke(options);
            },
            options: options =>
            {
                options.NextRandom = () => random;
                options.Resilience = resilience ?? options.Resilience;
            });
    }

    private void Subscribe(string subject)
    {
        _catalog.Subscribe(subject);
        _configurations.PutApp(Execution(subject), subject);
    }

    private void SubscribeFailing(params string[] subjects)
    {
        foreach (var subject in subjects)
        {
            Subscribe(subject);
            _configurations.Fail(Execution(subject), HttpStatusCode.ServiceUnavailable);
        }
    }

    private void Heal(params string[] subjects)
    {
        foreach (var subject in subjects)
        {
            _configurations.Heal(Execution(subject));
        }
    }

    // Nothing is listed a millisecond before, and one poll starts then.
    private async Task ShouldPollNextAfterAsync(SubscriptionsHarness harness, TimeSpan delay)
    {
        var polls = _catalog.Lists("executions").Count;
        var timers = (_fixture.Time.Created, _fixture.Time.Active);

        // The fake clock fires a due timer within Advance, and the delay disposes its timer when it fires.
        _fixture.Time.Advance(delay - TimeSpan.FromMilliseconds(1));
        (_fixture.Time.Created, _fixture.Time.Active).ShouldBe(timers);
        _catalog.Lists("executions").Count.ShouldBe(polls);

        await harness.NextPollAsync(TimeSpan.FromMilliseconds(1));
        _catalog.Lists("executions").Count.ShouldBe(polls + 1);
    }
}
