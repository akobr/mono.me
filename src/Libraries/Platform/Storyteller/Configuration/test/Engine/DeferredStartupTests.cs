using System.ComponentModel.DataAnnotations;
using System.Net;
using _42.Platform.Storyteller.Sdk.Configuring.Engine;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace _42.Platform.Storyteller.Sdk.Configuring.UnitTests.Engine;

public sealed class DeferredStartupTests : IDisposable
{
    private readonly EngineFixture _fixture = new();

    [Fact]
    public void ADeferredStart_SendsNoRequest_AndStartsEmpty_WithoutAnError()
    {
        var (root, engine) = _fixture.Build(Deferred);

        root["App:Name"].ShouldBeNull();
        _fixture.Http.Requests.ShouldBeEmpty();
        engine.IsAwaitingFirstRead.ShouldBeTrue();

        var status = engine.Status;
        status.Origin.ShouldBe(StorytellerConfigurationOrigin.Empty);
        status.IsDegraded.ShouldBeTrue();
        status.IsRolledBack.ShouldBeFalse("no document has come yet");
        status.LastError.ShouldBeNull();
        status.ConsecutiveFailures.ShouldBe(0);
        status.LastAppliedAt.ShouldBeNull();

        var started = _fixture.Logs.Entries.ShouldHaveSingleItem();
        started.Level.ShouldBe(LogLevel.Information);
        started.Message.ShouldContain("without waiting for the platform");
        started.Message.ShouldContain(TestDocuments.Key);
    }

    [Fact]
    public void ADeferredStart_StartsFromACacheEntry_WithoutARequest()
    {
        SeedCache("cached");
        var requests = _fixture.Http.Requests.Count;

        var (root, engine) = _fixture.Build(options =>
        {
            Deferred(options);
            options.CacheDirectory = EngineFixture.CacheDirectory;
        });

        root["App:Name"].ShouldBe("cached");
        _fixture.Http.Requests.Count.ShouldBe(requests);
        engine.Status.Origin.ShouldBe(StorytellerConfigurationOrigin.Cache);
        engine.IsAwaitingFirstRead.ShouldBeTrue();
    }

    [Fact]
    public void ACacheEntryThatDoesNotApply_StartsEmpty()
    {
        SeedCache("cached");

        var (root, engine) = _fixture.Build(options =>
        {
            Deferred(options);
            options.CacheDirectory = EngineFixture.CacheDirectory;
            options.ReferenceResolver = new References.FakeResolver { Accepts = _ => true, Respond = (_, _) => throw new SecretResolutionException("No vault.", isTransient: false) };
        });

        root["App:Name"].ShouldBeNull();
        engine.Status.Origin.ShouldBe(StorytellerConfigurationOrigin.Empty);
        engine.Status.LastError.ShouldBeNull();
    }

    // Nothing polls before the first read: a poll before the host has started could apply a document that no
    // IOptionsMonitor rolls back yet. Without a host, TryRefreshAsync makes the first read, and the polls follow it.
    [Fact]
    public async Task WithoutAHost_NothingIsReadUntilTryRefreshAsync_AndThePollsFollowTheFirstRead()
    {
        var (root, engine) = _fixture.Build(Deferred);

        await _fixture.AdvanceAsync(engine, TimeSpan.FromMinutes(5));

        _fixture.Http.Requests.ShouldBeEmpty();
        engine.IsAwaitingFirstRead.ShouldBeTrue();

        _fixture.RespondDocument("one", EngineFixture.Tag(1));
        (await engine.TryRefreshAsync()).ShouldBeTrue();

        root["App:Name"].ShouldBe("one");
        engine.Status.Origin.ShouldBe(StorytellerConfigurationOrigin.Platform);
        engine.Status.IsDegraded.ShouldBeFalse();
        engine.IsAwaitingFirstRead.ShouldBeFalse();
        _fixture.Logs.Entries.ShouldContain(entry => entry.Message.Contains("Applied version 3"));

        _fixture.RespondNotModified(EngineFixture.Tag(1));
        await _fixture.AdvanceAsync(engine, TimeSpan.FromSeconds(30));

        _fixture.Http.Requests.Count.ShouldBe(2);
        _fixture.Http.Requests[^1].Headers["If-None-Match"].ShouldBe(EngineFixture.Tag(1));
    }

    // A switch whose caller cancelled it read nothing, so the first read is still the one of the host.
    [Fact]
    public async Task ASwitchCancelledBeforeTheFirstRead_StartsNoPolls()
    {
        var (root, engine) = _fixture.Build(Deferred);
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(() => engine.SwitchKeyAsync(engine.ActiveKey, cancelled.Token));
        await _fixture.AdvanceAsync(engine, TimeSpan.FromMinutes(5));

        _fixture.Http.Requests.ShouldBeEmpty();
        engine.IsAwaitingFirstRead.ShouldBeTrue();

        await AssertTheFirstReadStartsThePollsAsync(root, engine);
    }

    // The same when the caller gives up while the platform answers.
    [Fact]
    public async Task ASwitchCancelledDuringItsRead_StartsNoPolls()
    {
        var (root, engine) = _fixture.Build(Deferred);
        using var caller = new CancellationTokenSource();
        var gate = new GatedResponse(() => EngineFixture.Document("late", EngineFixture.Tag(9)));
        _fixture.Http.Respond(gate.RespondAsync);

        var switching = engine.SwitchKeyAsync(engine.ActiveKey, caller.Token);
        await gate.Entered;
        await caller.CancelAsync();
        await Should.ThrowAsync<OperationCanceledException>(() => switching);
        await _fixture.AdvanceAsync(engine, TimeSpan.FromMinutes(5));

        _fixture.Http.Requests.ShouldHaveSingleItem();
        engine.IsAwaitingFirstRead.ShouldBeTrue();

        await AssertTheFirstReadStartsThePollsAsync(root, engine);
    }

    // A switch that got its answer, or a failure, made the first read: the polls follow it.
    [Theory]
    [InlineData(HttpStatusCode.OK)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task ASwitchBeforeTheHost_IsTheFirstRead_AndThePollsFollowIt(HttpStatusCode status)
    {
        var (root, engine) = _fixture.Build(Deferred);

        if (status == HttpStatusCode.OK)
        {
            _fixture.RespondDocument("one", EngineFixture.Tag(1));
            await engine.SwitchKeyAsync(engine.ActiveKey);
        }
        else
        {
            _fixture.Http.Respond(status);
            await Should.ThrowAsync<StorytellerConfigurationException>(() => engine.SwitchKeyAsync(engine.ActiveKey));
        }

        engine.IsAwaitingFirstRead.ShouldBeFalse();
        _fixture.RespondDocument("two", EngineFixture.Tag(2));
        await _fixture.AdvanceAsync(engine, TimeSpan.FromSeconds(30));

        root["App:Name"].ShouldBe("two");
    }

    // A root built again before the host has started, after the last one was disposed.
    [Fact]
    public async Task ARestartBeforeTheFirstRead_StartsNoPolls()
    {
        var builder = new ConfigurationBuilder();
        var engine = _fixture.Add(builder, Deferred);
        ((IDisposable)builder.Build()).Dispose();
        var root = _fixture.Track(builder.Build());

        await _fixture.AdvanceAsync(engine, TimeSpan.FromMinutes(5));

        _fixture.Http.Requests.ShouldBeEmpty();
        engine.IsAwaitingFirstRead.ShouldBeTrue();

        await AssertTheFirstReadStartsThePollsAsync(root, engine);
    }

    // The host starts the first read once. When the last root was disposed while it ran, nobody starts it again, so the
    // polls of the next root make it.
    [Fact]
    public async Task ARestartDuringTheFirstRead_LeavesItToThePolls()
    {
        var builder = new ConfigurationBuilder();
        var engine = _fixture.Add(builder, Deferred);
        var gate = new GatedResponse(() => EngineFixture.Document("late", EngineFixture.Tag(9)));
        _fixture.Http.Respond(gate.RespondAsync);
        var first = builder.Build();
        engine.StartFirstRead();
        await gate.Entered;

        ((IDisposable)first).Dispose();
        var root = _fixture.Track(builder.Build());
        engine.IsAwaitingFirstRead.ShouldBeTrue();
        _fixture.RespondDocument("one", EngineFixture.Tag(1));
        await _fixture.AdvanceAsync(engine, TimeSpan.FromSeconds(30));

        root["App:Name"].ShouldBe("one");
        engine.Status.Origin.ShouldBe(StorytellerConfigurationOrigin.Platform);
    }

    // The time between Build() and the start of the host (migrations, a wait for a dependency) can outlast the refresh
    // interval: no poll reads then, so a document that fails ValidateOnStart is rolled back at the first read instead of
    // stopping the start.
    [Fact]
    public async Task ADocumentThatWouldFailTheValidationOfTheStart_IsNotReadBeforeTheHostStarts()
    {
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Configuration.AddStoryteller(
            _fixture.Configure(options =>
            {
                Deferred(options);
                options.RefreshInterval = TimeSpan.FromSeconds(1);
            }),
            out var refresher);
        builder.Services.AddStorytellerConfiguration();
        builder.Services.AddOptions<ListenOptions>().Bind(builder.Configuration.GetSection("App")).ValidateDataAnnotations().ValidateOnStart();
        using var host = builder.Build();
        _fixture.Http.Otherwise = (_, _) => Task.FromResult(EngineFixture.Document("bad", EngineFixture.Tag(1), port: 0));

        // Without resolving any monitor, as a host that does other work before it runs.
        _fixture.Time.Advance(TimeSpan.FromSeconds(10));
        _fixture.Http.Requests.ShouldBeEmpty();

        await host.StartAsync();
        await WaitUntilAsync(() => refresher.Status.LastError is not null && builder.Configuration["App:Name"] is null);

        refresher.Status.LastError!.Message.ShouldContain("did not bind");
        host.Services.GetRequiredService<IOptionsMonitor<ListenOptions>>().CurrentValue.Port.ShouldBe(80);

        await host.StopAsync();
    }

    // The first read waits for the other hosted services: a Functions worker connects to its host in one, and the API
    // answers its own read only after that.
    [Fact]
    public async Task TheFirstRead_StartsAfterTheOtherHostedServicesHaveStarted()
    {
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Configuration.AddStoryteller(_fixture.Configure(Deferred, withLogs: false), out var refresher);
        var probe = new StartProbe(_fixture.Http);
        builder.Services.AddSingleton<IHostedService>(probe);
        builder.Services.AddStorytellerConfiguration();
        using var host = builder.Build();
        _fixture.RespondDocument("one", EngineFixture.Tag(1));

        await host.StartAsync();
        await WaitUntilAsync(() => refresher.Status.Origin == StorytellerConfigurationOrigin.Platform);

        probe.RequestsAtStart.ShouldBe(0);
        probe.RequestsAtStarted.ShouldBe(0);
        _fixture.Http.Requests.ShouldHaveSingleItem();

        await host.StopAsync();
    }

    [Fact]
    public async Task TryRefreshAsync_MakesTheFirstRead()
    {
        var (root, engine) = _fixture.Build(options =>
        {
            Deferred(options);
            options.RefreshInterval = TimeSpan.Zero;
        });
        _fixture.RespondDocument("one", EngineFixture.Tag(1));

        (await engine.TryRefreshAsync()).ShouldBeTrue();

        root["App:Name"].ShouldBe("one");
        _fixture.Http.Requests.ShouldHaveSingleItem().Headers.ContainsKey("If-None-Match").ShouldBeFalse();
    }

    [Fact]
    public async Task AFailedFirstRead_IsNotThrown_AndIsInTheStatus()
    {
        var (root, engine) = _fixture.Build(Deferred);
        _fixture.Http.Respond(HttpStatusCode.NotFound, TestDocuments.ErrorJson);

        (await engine.TryRefreshAsync()).ShouldBeFalse();

        root["App:Name"].ShouldBeNull();
        engine.IsAwaitingFirstRead.ShouldBeFalse();
        var status = engine.Status;
        status.LastError.ShouldNotBeNull().StatusCode.ShouldBe(404);
        status.ConsecutiveFailures.ShouldBe(1);
        var warning = _fixture.Logs.Entries.Where(entry => entry.Level == LogLevel.Warning).ShouldHaveSingleItem();
        warning.Message.ShouldContain("definitive");
        warning.Message.ShouldContain("nothing from the platform is applied yet");
    }

    [Fact]
    public async Task AHost_MakesTheFirstReadWhenItHasStarted_AndAnOptionsMonitorSeesTheDocument()
    {
        var logs = new RecordingLoggerFactory();
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Configuration.AddStoryteller(_fixture.Configure(Deferred, withLogs: false), out var refresher);
        builder.Services.AddSingleton<ILoggerFactory>(logs);
        builder.Services.AddStorytellerConfiguration();
        builder.Services.AddOptions<ListenOptions>().Bind(builder.Configuration.GetSection("App")).ValidateDataAnnotations().ValidateOnStart();
        using var host = builder.Build();
        var gate = new GatedResponse(() => EngineFixture.Document("one", EngineFixture.Tag(1), port: 8080));
        _fixture.Http.Respond(gate.RespondAsync);
        var monitor = host.Services.GetRequiredService<IOptionsMonitor<ListenOptions>>();
        var changed = new TaskCompletionSource<ListenOptions>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var listener = monitor.OnChange(options => changed.TrySetResult(options));

        // Nothing is read while the host is built.
        _fixture.Http.Requests.ShouldBeEmpty();

        await host.StartAsync();
        await gate.Entered;

        var ours = Ours(logs);
        var started = ours.ShouldHaveSingleItem();
        started.Level.ShouldBe(LogLevel.Information);
        started.Message.ShouldContain("without waiting for the platform");
        monitor.CurrentValue.Port.ShouldBe(80);

        gate.Release();

        (await changed.Task.WaitAsync(EngineFixture.Patience)).Port.ShouldBe(8080);
        monitor.CurrentValue.Name.ShouldBe("one");
        refresher.Status.Origin.ShouldBe(StorytellerConfigurationOrigin.Platform);
        Ours(logs).ShouldNotContain(entry => entry.Level >= LogLevel.Warning);

        await host.StopAsync();
    }

    [Fact]
    public async Task ADocumentThatFailsTheValidationOfTheStart_IsRolledBack_AndTheHostKeepsRunning()
    {
        var logs = new RecordingLoggerFactory();
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Configuration.AddStoryteller(_fixture.Configure(Deferred, withLogs: false), out var refresher);
        builder.Services.AddSingleton<ILoggerFactory>(logs);
        builder.Services.AddStorytellerConfiguration();
        builder.Services.AddOptions<ListenOptions>().Bind(builder.Configuration.GetSection("App")).ValidateDataAnnotations().ValidateOnStart();
        using var host = builder.Build();
        var gate = new GatedResponse(() => EngineFixture.Document("bad", EngineFixture.Tag(1), port: 0));
        _fixture.Http.Respond(gate.RespondAsync);
        var monitor = host.Services.GetRequiredService<IOptionsMonitor<ListenOptions>>();

        await host.StartAsync();
        await gate.Entered;
        gate.Release();

        // The rollback is notified in a pass of its own.
        await WaitUntilAsync(() => refresher.Status.LastError is not null && builder.Configuration["App:Name"] is null);

        refresher.Status.LastError!.Message.ShouldContain("did not bind");
        monitor.CurrentValue.Port.ShouldBe(80);
        Ours(logs).ShouldContain(entry => entry.Level == LogLevel.Warning && entry.Message.Contains("did not bind"));

        await host.StopAsync();
    }

    [Fact]
    public async Task AFirstReadThatFailedBeforeTheHostStarted_IsReportedAsDegradedOnce_AndNotReadAgain()
    {
        var logs = new RecordingLoggerFactory();
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Configuration.AddStoryteller(_fixture.Configure(Deferred, withLogs: false), out var refresher);
        builder.Services.AddSingleton<ILoggerFactory>(logs);
        builder.Services.AddStorytellerConfiguration();
        using var host = builder.Build();
        _fixture.Http.Respond(HttpStatusCode.ServiceUnavailable);
        (await refresher.TryRefreshAsync()).ShouldBeFalse();

        await host.StartAsync();

        var degraded = Ours(logs).ShouldHaveSingleItem();
        degraded.Level.ShouldBe(LogLevel.Warning);
        degraded.Message.ShouldContain("degraded");
        _fixture.Http.Requests.ShouldHaveSingleItem();

        await host.StopAsync();
    }

    [Fact]
    public async Task WithTheRefreshOff_TheHostStillMakesTheFirstRead()
    {
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Configuration.AddStoryteller(
            _fixture.Configure(options =>
            {
                Deferred(options);
                options.RefreshInterval = TimeSpan.Zero;
            }),
            out var refresher);
        builder.Services.AddStorytellerConfiguration();
        using var host = builder.Build();
        _fixture.RespondDocument("one", EngineFixture.Tag(1));

        await host.StartAsync();
        await WaitUntilAsync(() => refresher.Status.Origin == StorytellerConfigurationOrigin.Platform);

        builder.Configuration["App:Name"].ShouldBe("one");

        await host.StopAsync();
    }

    [Fact]
    public async Task ABlockingSource_IsNotReadAgain_WhenTheHostStarts()
    {
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        _fixture.RespondDocument("one", EngineFixture.Tag(1));
        builder.Configuration.AddStoryteller(_fixture.Configure(), out _);
        builder.Services.AddStorytellerConfiguration();
        using var host = builder.Build();

        await host.StartAsync();
        await host.StopAsync();

        _fixture.Http.Requests.ShouldHaveSingleItem();
    }

    public void Dispose()
    {
        _fixture.Dispose();
    }

    private static void Deferred(StorytellerConfigurationOptions options)
    {
        options.Startup = StorytellerStartup.Deferred;
    }

    // The host logs too.
    private static List<RecordingLoggerFactory.LogEntry> Ours(RecordingLoggerFactory logs)
    {
        return [.. logs.Entries.Where(entry => entry.Category.StartsWith("_42.Platform.Storyteller", StringComparison.Ordinal))];
    }

    private async Task AssertTheFirstReadStartsThePollsAsync(IConfiguration root, StorytellerConfigurationEngine engine)
    {
        var requests = _fixture.Http.Requests.Count;
        _fixture.RespondDocument("one", EngineFixture.Tag(1));
        engine.StartFirstRead();
        await WaitUntilAsync(() => engine.Status.Origin == StorytellerConfigurationOrigin.Platform && root["App:Name"] == "one");

        // One more run, so the first one has ended and armed the timer before the clock moves.
        _fixture.RespondNotModified(EngineFixture.Tag(1));
        (await engine.TryRefreshAsync()).ShouldBeTrue();

        _fixture.RespondDocument("two", EngineFixture.Tag(2));
        await _fixture.AdvanceAsync(engine, TimeSpan.FromSeconds(30));

        root["App:Name"].ShouldBe("two");
        _fixture.Http.Requests.Count.ShouldBe(requests + 3);
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        using var patience = new CancellationTokenSource(EngineFixture.Patience);

        while (!condition())
        {
            await Task.Delay(10, patience.Token);
        }
    }

    private void SeedCache(string name)
    {
        _fixture.RespondDocument(name, EngineFixture.Tag(1));

        using var root = (IDisposable)new ConfigurationBuilder()
            .AddStoryteller(_fixture.Configure(options => options.CacheDirectory = EngineFixture.CacheDirectory))
            .Build();
    }

    // Valid when empty, so a start without the platform passes its validation; a port of 0 does not bind.
    public sealed class ListenOptions
    {
        public string? Name { get; set; }

        [Range(1, 65535)]
        public int Port { get; set; } = 80;
    }

    // A hosted service registered before the hand-over: what was requested when it started, and when the host had
    // started up to it.
    private sealed class StartProbe : IHostedLifecycleService
    {
        private readonly StubHttpHandler _http;

        public StartProbe(StubHttpHandler http)
        {
            _http = http;
        }

        public int RequestsAtStart { get; private set; } = -1;

        public int RequestsAtStarted { get; private set; } = -1;

        public Task StartingAsync(CancellationToken cancellationToken)
        {
            return Task.CompletedTask;
        }

        public async Task StartAsync(CancellationToken cancellationToken)
        {
            // A start that takes a while, as a connection does.
            await Task.Delay(50, cancellationToken);
            RequestsAtStart = _http.Requests.Count;
        }

        public Task StartedAsync(CancellationToken cancellationToken)
        {
            RequestsAtStarted = _http.Requests.Count;
            return Task.CompletedTask;
        }

        public Task StoppingAsync(CancellationToken cancellationToken)
        {
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken)
        {
            return Task.CompletedTask;
        }

        public Task StoppedAsync(CancellationToken cancellationToken)
        {
            return Task.CompletedTask;
        }
    }
}
