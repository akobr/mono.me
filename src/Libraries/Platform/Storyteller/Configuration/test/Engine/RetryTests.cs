using System.Net;
using _42.Platform.Storyteller.Sdk.Configuring.Engine;
using _42.Platform.Storyteller.Sdk.Credentials;
using _42.Platform.Storyteller.Sdk.Resilience;
using Microsoft.Extensions.Primitives;

namespace _42.Platform.Storyteller.Sdk.Configuring.UnitTests.Engine;

// When the engine reads again after a failed read, with the default interval of 2 minutes. The jitter's r is 0, so a
// normal delay is 108 s, and a retry comes exactly at its step.
public sealed class RetryTests : IDisposable
{
    private static readonly TimeSpan Normal = TimeSpan.FromSeconds(108);

    private readonly EngineFixture _fixture = new() { Random = 0 };

    public RetryTests()
    {
        _fixture.Environment.Remove("STORYTELLER_REFRESH_INTERVAL");
    }

    [Theory]
    [InlineData(0.0, 108)]
    [InlineData(1.0, 132)]
    public async Task WithoutAnInterval_TheSourcePollsEveryTwoMinutes(double random, int seconds)
    {
        _fixture.Random = random;
        _fixture.RespondDocument("one", EngineFixture.Tag(1));
        var (_, engine) = _fixture.Build();
        _fixture.Http.Otherwise = (_, _) => Task.FromResult(EngineFixture.NotModified(EngineFixture.Tag(1)));

        await ShouldReadNextAfterAsync(engine, TimeSpan.FromSeconds(seconds));
        await ShouldReadNextAfterAsync(engine, TimeSpan.FromSeconds(seconds));
    }

    [Fact]
    public async Task AnOutage_IsReadAgainAfter15_30And60Seconds_ThenAtTheInterval_UntilThePlatformAnswers()
    {
        var engine = await StartAndFailAsync(HttpStatusCode.ServiceUnavailable);

        await ShouldReadNextAfterAsync(engine, TimeSpan.FromSeconds(15));
        await ShouldReadNextAfterAsync(engine, TimeSpan.FromSeconds(15));
        await ShouldReadNextAfterAsync(engine, TimeSpan.FromSeconds(30));
        await ShouldReadNextAfterAsync(engine, Normal);
        engine.Status.ConsecutiveFailures.ShouldBe(5);

        _fixture.Http.Otherwise = (_, _) => Task.FromResult(EngineFixture.Document("two", EngineFixture.Tag(2), version: 4));
        await ShouldReadNextAfterAsync(engine, Normal);
        engine.Status.ConsecutiveFailures.ShouldBe(0);

        // The next outage starts from the first step.
        _fixture.Http.Otherwise = (_, _) => Task.FromResult(StubHttpHandler.Response(HttpStatusCode.ServiceUnavailable));
        await ShouldReadNextAfterAsync(engine, Normal);
        await ShouldReadNextAfterAsync(engine, TimeSpan.FromSeconds(15));
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.NotFound)]
    public async Task ADefinitiveFailure_KeepsTheInterval(HttpStatusCode status)
    {
        var engine = await StartAndFailAsync(status);

        await ShouldReadNextAfterAsync(engine, Normal);
    }

    [Fact]
    public async Task ACredentialThatIsUnavailable_IsTriedAgainSooner()
    {
        var credential = new ToggleCredential();
        _fixture.RespondDocument("one", EngineFixture.Tag(1));
        var (_, engine) = _fixture.Build(options => options.Credential = credential);
        credential.Failure = StorytellerAuthenticationFailureReason.Unavailable;
        await _fixture.AdvanceAsync(engine, Normal);
        engine.Status.LastError.ShouldNotBeNull().IsTransient.ShouldBeTrue();
        credential.Failure = null;
        _fixture.RespondNotModified(EngineFixture.Tag(1));

        await ShouldReadNextAfterAsync(engine, TimeSpan.FromSeconds(15));

        engine.Status.ConsecutiveFailures.ShouldBe(0);
    }

    // The settings of an application that polls often stay what they are.
    [Fact]
    public async Task AShortInterval_IsKeptAfterAFailure()
    {
        _fixture.Environment["STORYTELLER_REFRESH_INTERVAL"] = "10s";
        _fixture.RespondDocument("one", EngineFixture.Tag(1));
        var (_, engine) = _fixture.Build();
        _fixture.Http.Otherwise = (_, _) => Task.FromResult(StubHttpHandler.Response(HttpStatusCode.ServiceUnavailable));

        for (var poll = 0; poll < 10; poll++)
        {
            await ShouldReadNextAfterAsync(engine, TimeSpan.FromSeconds(9));
        }
    }

    // A refresh that the application asks for counts as every other run, and does not wait for the timer.
    [Fact]
    public async Task ARefreshThatFails_BringsTheNextPollForward_AndOneThatSucceedsEndsTheRetries()
    {
        _fixture.RespondDocument("one", EngineFixture.Tag(1));
        var (_, engine) = _fixture.Build();
        _fixture.Http.Respond(HttpStatusCode.ServiceUnavailable);
        (await engine.TryRefreshAsync()).ShouldBeFalse();
        _fixture.Http.Respond(HttpStatusCode.ServiceUnavailable);
        await ShouldReadNextAfterAsync(engine, TimeSpan.FromSeconds(15));

        _fixture.Http.Otherwise = (_, _) => Task.FromResult(EngineFixture.NotModified(EngineFixture.Tag(1)));
        (await engine.TryRefreshAsync()).ShouldBeTrue();

        await ShouldReadNextAfterAsync(engine, Normal);
    }

    // The application is still busy with the document of one read when the next read fails.
    [Fact]
    public async Task ASlowChangeCallback_DoesNotEndTheRetriesOfANewerRead()
    {
        using var entered = new SemaphoreSlim(0);
        using var release = new SemaphoreSlim(0);
        _fixture.RespondDocument("one", EngineFixture.Tag(1));
        var (root, engine) = _fixture.Build();
        using var registration = ChangeToken.OnChange(root.GetReloadToken, () =>
        {
            entered.Release();
            release.Wait(EngineFixture.Patience);
        });
        _fixture.RespondDocument("two", EngineFixture.Tag(2), version: 4);
        var slow = engine.TryRefreshAsync();
        (await entered.WaitAsync(EngineFixture.Patience, TestContext.Current.CancellationToken)).ShouldBeTrue();
        _fixture.Http.Otherwise = (_, _) => Task.FromResult(StubHttpHandler.Response(HttpStatusCode.ServiceUnavailable));

        (await engine.TryRefreshAsync()).ShouldBeFalse();
        slow.IsCompleted.ShouldBeFalse();
        release.Release();
        (await slow).ShouldBeTrue();

        await ShouldReadNextAfterAsync(engine, TimeSpan.FromSeconds(15));
    }

    [Fact]
    public async Task ADeferredFirstReadThatFails_IsTriedAgainSooner()
    {
        _fixture.Http.Otherwise = (_, _) => Task.FromResult(StubHttpHandler.Response(HttpStatusCode.ServiceUnavailable));
        var (root, engine) = _fixture.Build(options => options.Startup = StorytellerStartup.Deferred);
        (await engine.TryRefreshAsync()).ShouldBeFalse();
        await ShouldReadNextAfterAsync(engine, TimeSpan.FromSeconds(15));

        _fixture.Http.Otherwise = (_, _) => Task.FromResult(EngineFixture.Document("one", EngineFixture.Tag(1)));
        await ShouldReadNextAfterAsync(engine, TimeSpan.FromSeconds(15));

        root["App:Name"].ShouldBe("one");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AStartWithoutThePlatform_IsTriedAgainSooner(bool hasCache)
    {
        if (hasCache)
        {
            _fixture.RespondDocument("cached", EngineFixture.Tag(1));
            using var earlier = (IDisposable)_fixture.Build(options => options.CacheDirectory = EngineFixture.CacheDirectory).Root;
        }

        _fixture.Http.Otherwise = (_, _) => Task.FromResult(StubHttpHandler.Response(HttpStatusCode.ServiceUnavailable));
        var (root, engine) = _fixture.Build(options =>
        {
            options.Optional = true;
            options.CacheDirectory = hasCache ? EngineFixture.CacheDirectory : null;
        });
        engine.Status.Origin.ShouldBe(hasCache ? StorytellerConfigurationOrigin.Cache : StorytellerConfigurationOrigin.Empty);

        _fixture.Http.Otherwise = (_, _) => Task.FromResult(EngineFixture.Document("two", EngineFixture.Tag(2), version: 4));
        await ShouldReadNextAfterAsync(engine, TimeSpan.FromSeconds(15));

        root["App:Name"].ShouldBe("two");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheNextPoll_WaitsForTheRetryAfter(bool isDate)
    {
        var engine = await StartAndFailAsync(
            HttpStatusCode.TooManyRequests,
            () => isDate ? _fixture.Time.GetUtcNow().AddSeconds(300).ToString("R") : "300");

        await ShouldReadNextAfterAsync(engine, TimeSpan.FromSeconds(300));
    }

    // The pipeline waits for the header within the read, until ReadTimeout ends it: the failure is a timeout, and the
    // poll keeps to the header all the same.
    [Fact]
    public async Task ARetryAfterLongerThanReadTimeout_IsKept_ThoughTheReadTimedOut()
    {
        _fixture.RespondDocument("one", EngineFixture.Tag(1));
        var (_, engine) = _fixture.Build(options =>
        {
            // Long enough for a startup on a loaded machine.
            options.ReadTimeout = TimeSpan.FromSeconds(1);
            options.Resilience = new StorytellerResilienceOptions { MaxRetryAttempts = 1, MinimumThroughput = 1000 };
        });
        _fixture.Http.Otherwise = (_, _) => Task.FromResult(StubHttpHandler.Response(HttpStatusCode.TooManyRequests, null, ("Retry-After", "40")));

        await ShouldReadNextAfterAsync(engine, Normal);
        engine.Status.LastError.ShouldNotBeNull().StatusCode.ShouldBeNull();

        await ShouldReadNextAfterAsync(engine, TimeSpan.FromSeconds(40));
    }

    [Fact]
    public async Task ARefreshThatTheApplicationAsksFor_DoesNotWaitForTheRetryAfter_ButThePollAfterItDoes()
    {
        var engine = await StartAndFailAsync(HttpStatusCode.TooManyRequests, () => "300");
        _fixture.Time.Advance(TimeSpan.FromSeconds(100));
        _fixture.RespondNotModified(EngineFixture.Tag(1));

        (await engine.TryRefreshAsync()).ShouldBeTrue();

        await ShouldReadNextAfterAsync(engine, TimeSpan.FromSeconds(200));
    }

    // The poll came due while the refresh was on its way, and the refresh got the header.
    [Fact]
    public async Task APollThatWaitedForARefresh_KeepsToTheRetryAfterOfThatRefresh()
    {
        var sent = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var answer = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        _fixture.RespondDocument("one", EngineFixture.Tag(1));
        var (_, engine) = _fixture.Build();
        _fixture.Http.Respond((_, _) =>
        {
            sent.SetResult();
            return answer.Task;
        });
        _fixture.Http.Otherwise = (_, _) => Task.FromResult(EngineFixture.NotModified(EngineFixture.Tag(1)));
        var refresh = engine.TryRefreshAsync();
        await sent.Task.WaitAsync(EngineFixture.Patience, TestContext.Current.CancellationToken);
        _fixture.Time.Advance(Normal);
        var poll = engine.TimerRun;
        poll.IsCompleted.ShouldBeFalse();

        answer.SetResult(StubHttpHandler.Response(HttpStatusCode.TooManyRequests, null, ("Retry-After", "300")));

        (await refresh).ShouldBeFalse();
        await poll.WaitAsync(EngineFixture.Patience, TestContext.Current.CancellationToken);
        _fixture.Http.Requests.Count.ShouldBe(2);
        await ShouldReadNextAfterAsync(engine, TimeSpan.FromSeconds(300));
    }

    public void Dispose()
    {
        _fixture.Dispose();
    }

    // A source that started from the platform, and whose first poll and every request after it fails.
    private async Task<StorytellerConfigurationEngine> StartAndFailAsync(HttpStatusCode status, Func<string>? retryAfter = null)
    {
        _fixture.RespondDocument("one", EngineFixture.Tag(1));
        var (_, engine) = _fixture.Build();
        _fixture.Http.Otherwise = (_, _) => Task.FromResult(retryAfter is null
            ? StubHttpHandler.Response(status)
            : StubHttpHandler.Response(status, null, ("Retry-After", retryAfter())));
        await ShouldReadNextAfterAsync(engine, Normal);
        engine.Status.ConsecutiveFailures.ShouldBe(1);
        return engine;
    }

    // Nothing is sent a millisecond before, and one request then.
    private async Task ShouldReadNextAfterAsync(StorytellerConfigurationEngine engine, TimeSpan delay)
    {
        var requests = _fixture.Http.Requests.Count;

        await _fixture.AdvanceAsync(engine, delay - TimeSpan.FromMilliseconds(1));
        _fixture.Http.Requests.Count.ShouldBe(requests);

        await _fixture.AdvanceAsync(engine, TimeSpan.FromMilliseconds(1));
        _fixture.Http.Requests.Count.ShouldBe(requests + 1);
    }
}
