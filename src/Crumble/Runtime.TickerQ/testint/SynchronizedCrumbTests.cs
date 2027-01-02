using _42.Crumble.SourceGenerator.Shared.UnitTests;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Shouldly;
using Xunit;

namespace _42.Crumble.Runtime.TickerQ.IntegrationTests;

/// <summary>A synchronised crumb runs once at a time for each context key, in the order of its calls.</summary>
public sealed class SynchronizedCrumbTests : IAsyncDisposable
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

    private readonly Application _application = new(static services => services
        .AddSingleton<WorkLog>()
        .Configure<TickerQCrumbSettings>(static settings => settings.MaxRunningStarts = 3));

    private WorkLog Log => _application.Get<WorkLog>();

    private ISynchronizedCrumbsExecutor Crumbs => _application.Get<ISynchronizedCrumbsExecutor>();

    public ValueTask DisposeAsync() => _application.DisposeAsync();

    [Fact]
    public async Task Calls_and_starts_run_one_after_another_in_their_order()
    {
        var calls = Enumerable.Range(0, 50).Select(number => number % 2 == 0
            ? Crumbs.Work(number)
            : _application.Flow.StartCrumbAsync(CrumbKeys.SynchronizedCrumbs.Work, number)).ToList();

        await Task.WhenAll(calls).WaitAsync(Limit);
        await Crumbs.Work(50).WaitAsync(Limit);

        Log.Done.ShouldBe(Enumerable.Range(0, 51));
        Log.MostRunning.ShouldBe(1);
    }

    [Fact]
    public async Task Calls_under_different_keys_run_at_the_same_time()
    {
        await Task.WhenAll(Enumerable.Range(0, 20).Select(async number =>
        {
            using var running = RunningCrumbContext.Enter(new CrumbExecutionContext { ContextKey = $"tenant-{number}" });
            await Crumbs.Work(number);
        })).WaitAsync(Limit);

        Log.MostRunning.ShouldBeGreaterThan(1);
    }

    /// <summary>
    /// A worker of TickerQ starts a job and does not wait for its end. Otherwise crumbs that wait for the ones they have called
    /// could take all workers, and wait for ever.
    /// </summary>
    [Fact]
    public async Task Crumbs_that_wait_for_others_do_not_hold_the_only_worker_of_TickerQ()
    {
        await using var application = new Application(
            static services => services.AddSingleton<WorkLog>(),
            static jobs => jobs.ConfigureScheduler(static scheduler => scheduler.MaxConcurrency = 1));
        var crumbs = application.Get<ISynchronizedCrumbsExecutor>();

        await Task.WhenAll(Enumerable.Range(0, 20).Select(async number =>
        {
            using var running = RunningCrumbContext.Enter(new CrumbExecutionContext { ContextKey = $"tenant-{number}" });
            await crumbs.CallMany();
        })).WaitAsync(Limit);

        application.Get<WorkLog>().Done.Count.ShouldBe(100);
    }

    [Fact]
    public async Task Calls_of_another_crumb_run_at_the_same_time()
    {
        await Task.WhenAll(Enumerable.Range(0, 20).Select(number => Crumbs.WorkAtOnce(number))).WaitAsync(Limit);

        Log.MostRunning.ShouldBeGreaterThan(1);
    }

    [Fact]
    public async Task Starts_of_another_crumb_run_up_to_the_limit_at_the_same_time()
    {
        foreach (var number in Enumerable.Range(0, 30))
        {
            await _application.Flow.StartCrumbAsync(CrumbKeys.SynchronizedCrumbs.WorkAtOnce, number);
        }

        await _application.StopAsync(); // it waits for all of them

        Log.Done.Count.ShouldBe(30);
        Log.MostRunning.ShouldBe(3);
    }

    [Fact]
    public async Task A_call_that_would_wait_for_its_own_caller_fails()
    {
        var failure = await Should.ThrowAsync<InvalidOperationException>(() => Crumbs.CallItself(1).WaitAsync(Limit));

        failure.Message.ShouldContain(CrumbKeys.SynchronizedCrumbs.CallItself);
        await Crumbs.CallItself(0).WaitAsync(Limit); // the failure has given the turn back
    }

    [Fact]
    public async Task Of_two_crumbs_that_would_wait_for_each_other_one_fails()
    {
        var calls = new[] { Crumbs.Left(), Crumbs.Right() };

        await Should.ThrowAsync<InvalidOperationException>(() => Task.WhenAll(calls).WaitAsync(Limit));
        calls.ShouldAllBe(static call => call.IsCompleted);
    }

    [Fact]
    public async Task A_crumb_can_start_itself()
    {
        await _application.Flow.StartCrumbAsync(CrumbKeys.SynchronizedCrumbs.StartItself, 3);

        await _application.StopAsync(); // it waits for all of them

        Log.Done.ShouldBe([3, 2, 1, 0]);
    }

    [Fact]
    public async Task Many_calls_of_one_synchronised_caller_wait_only_for_each_other()
    {
        await Crumbs.CallMany().WaitAsync(Limit);

        Log.Done.ShouldBe([0, 1, 2, 3, 4]);
    }

    [Fact]
    public async Task An_output_is_the_one_of_its_run_although_the_next_run_changes_it()
    {
        var outputs = await Task.WhenAll(Enumerable.Range(0, 200).Select(number => Crumbs.Collect(number))).WaitAsync(Limit);

        outputs.Select(static output => output.Count).ShouldBe(Enumerable.Range(1, 200));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task During_the_stop_a_crumb_can_call_others_and_nobody_else_can(bool servicesStopAtOnce)
    {
        await using var application = new Application(services => services
            .AddSingleton<WorkLog>()
            .Configure<HostOptions>(options => options.ServicesStopConcurrently = servicesStopAtOnce));
        var log = application.Get<WorkLog>();
        await application.Flow.StartCrumbAsync(CrumbKeys.SynchronizedCrumbs.WorkDuringTheStop, 7);
        await log.Arrived.Task.WaitAsync(Limit);

        var stop = application.StopAsync();
        (await Should.ThrowAsync<InvalidOperationException>(() => application.Flow.StartCrumbAsync(CrumbKeys.SynchronizedCrumbs.Work, 8))).Message.ShouldContain("stops");
        application.Get<ICrumbHostState>().TakesCalls.ShouldBeFalse();

        log.Gate.SetResult();
        await stop.WaitAsync(Limit);
        log.Done.ShouldBe([7]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_stop_does_not_wait_for_callers_that_go_on(bool servicesStopAtOnce)
    {
        await using var application = new Application(services => services
            .AddSingleton<WorkLog>()
            .Configure<HostOptions>(options => (options.ServicesStopConcurrently, options.ShutdownTimeout) = (servicesStopAtOnce, 2 * Limit)));
        var log = application.Get<WorkLog>();
        var crumbs = application.Get<ISynchronizedCrumbsExecutor>();
        var ended = 0;
        var callers = Enumerable.Range(0, 32).Select(_ => CallUntilTheStopAsync()).ToList();
        await Task.Delay(200);

        await application.StopAsync().WaitAsync(Limit);
        await Task.WhenAll(callers).WaitAsync(Limit);

        // each call that was taken has run
        ended.ShouldBeGreaterThan(0);
        log.Done.Count.ShouldBe(ended);

        async Task CallUntilTheStopAsync()
        {
            while (true)
            {
                try
                {
                    await crumbs.WorkAtOnce(1);
                    Interlocked.Increment(ref ended);
                }
                catch (InvalidOperationException)
                {
                    return;
                }
            }
        }
    }

    /// <summary>TickerQ takes no call any more when all services stop at once, so the crumb could not call others.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_crumb_that_a_service_starts_when_it_stops_runs_in_full_or_not_at_all(bool servicesStopAtOnce)
    {
        await using var application = new Application(services => services
            .AddSingleton<WorkLog>()
            .AddHostedService<LastStarter>()
            .Configure<HostOptions>(options => options.ServicesStopConcurrently = servicesStopAtOnce));
        var log = application.Get<WorkLog>();
        log.Gate.SetResult();

        await application.StopAsync().WaitAsync(Limit);

        log.Arrived.Task.IsCompleted.ShouldBe(!servicesStopAtOnce);
        log.Done.ShouldBe(servicesStopAtOnce ? [] : [7]);
    }

    /// <summary>A web server is such a service: its last requests must not fail.</summary>
    [Fact]
    public async Task A_service_that_stops_before_the_crumbs_can_call_them_until_it_has_stopped()
    {
        var application = new Application(static services => services.AddSingleton<WorkLog>().AddHostedService<LastCaller>());
        var log = application.Get<WorkLog>();

        await application.DisposeAsync().AsTask().WaitAsync(Limit);

        log.Done.ShouldBe([7]);
    }

    /// <summary>An event that the source took before the stop is not lost, also when all services stop at once.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task During_the_stop_a_source_of_events_can_call_crumbs_until_it_has_settled(bool servicesStopAtOnce)
    {
        await using var application = new Application(services => services
            .AddSingleton<WorkLog>()
            .AddHostedService<SlowSource>()
            .Configure<HostOptions>(options => options.ServicesStopConcurrently = servicesStopAtOnce));
        var log = application.Get<WorkLog>();
        log.Gate.SetResult();

        await application.StopAsync().WaitAsync(Limit);

        log.Done.ShouldBe([7]);
    }

    /// <summary>Otherwise their work piles up while a long crumb of an event runs, and the time of the stop is over.</summary>
    [Fact]
    public async Task When_all_services_stop_at_once_nobody_else_can_call_while_the_events_settle()
    {
        await using var application = new Application(services => services
            .AddSingleton<WorkLog>()
            .AddHostedService<SlowSource>()
            .Configure<HostOptions>(options => options.ServicesStopConcurrently = true));
        var log = application.Get<WorkLog>();

        var stop = application.StopAsync();
        await log.Arrived.Task.WaitAsync(Limit);
        (await Should.ThrowAsync<InvalidOperationException>(() => application.Flow.StartCrumbAsync(CrumbKeys.SynchronizedCrumbs.Work, 8))).Message.ShouldContain("stops");

        using (RunningCrumbContext.Enter(new CrumbExecutionContext { ContextKey = "tenant" }))
        {
            await Should.ThrowAsync<InvalidOperationException>(() => application.Flow.StartCrumbAsync(CrumbKeys.SynchronizedCrumbs.Work, 9));
        }

        log.Gate.SetResult();
        await stop.WaitAsync(Limit);
        log.Done.ShouldBe([7]);
    }

    /// <summary>The host gives the signal of the application only after the step in which the events settle.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_crumb_that_ends_with_the_application_does_not_hold_up_the_stop(bool servicesStopAtOnce)
    {
        await using var application = new Application(services => services
            .AddSingleton<WorkLog>()
            .AddHostedService<SlowSource>()
            .Configure<HostOptions>(options => (options.ServicesStopConcurrently, options.ShutdownTimeout) = (servicesStopAtOnce, 2 * Limit)));
        var log = application.Get<WorkLog>();
        application.Get<IHostApplicationLifetime>().ApplicationStopping.Register(log.Gate.SetResult);

        await application.StopAsync().WaitAsync(Limit);

        log.Done.ShouldBe([7]);
    }

    /// <summary>
    /// Calls a crumb a while after the signal of the stop, for what it has taken before. It leaves the wait for this to the host.
    /// </summary>
    private sealed class SlowSource(EventSources sources, IFlowClient flow) : IHostedLifecycleService
    {
        public Task StartingAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task StartedAsync(CancellationToken cancellationToken)
        {
            sources.Add(WorkAsync());
            return Task.CompletedTask;
        }

        public Task StoppingAsync(CancellationToken cancellationToken) => sources.BeginStopAsync();

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task StoppedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        private async Task WorkAsync()
        {
            await Task.Delay(Timeout.Infinite, sources.Stopping).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            await Task.Delay(TimeSpan.FromMilliseconds(200));
            var context = new CrumbExecutionContext();
            context.SetEvent("slow", "source", "1");
            using var running = RunningCrumbContext.Enter(context);
            await flow.ExecuteCrumbAsync(CrumbKeys.SynchronizedCrumbs.WorkDuringTheStop, 7);
        }
    }

    /// <summary>Calls a crumb in its own stop.</summary>
    private sealed class LastCaller(IFlowClient flow) : IHostedService
    {
        public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task StopAsync(CancellationToken cancellationToken) => flow.ExecuteCrumbAsync(CrumbKeys.SynchronizedCrumbs.Work, 7);
    }

    /// <summary>Starts a crumb when the stop of the application has begun and no crumb runs.</summary>
    private sealed class LastStarter(IFlowClient flow) : IHostedLifecycleService
    {
        public Task StartingAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task StartedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public async Task StoppingAsync(CancellationToken cancellationToken)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(100), cancellationToken);

            try
            {
                await flow.StartCrumbAsync(CrumbKeys.SynchronizedCrumbs.WorkDuringTheStop, 7);
            }
            catch (InvalidOperationException)
            {
                // the application stops
            }
        }

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task StoppedAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
