using System.Reflection;
using System.Transactions;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Shouldly;
using TickerQ.DependencyInjection;
using TickerQ.Utilities.Entities;
using TickerQ.Utilities.Interfaces;
using TickerQ.Utilities.Interfaces.Managers;
using TickerQ.Utilities.Models;
using Xunit;

namespace _42.Crumble.Runtime.TickerQ.UnitTests;

/// <summary>What the runner does when TickerQ or its store does not do what it should.</summary>
public sealed class TickerQCrumbRunnerTests : IAsyncDisposable
{
    private const string Key = "Crumbs.Count";

    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

    private readonly Mock<ITimeTickerManager<TimeTickerEntity>> _jobs = new();
    private readonly Mock<ITickerPersistenceProvider<TimeTickerEntity, CronTickerEntity>> _store = new();
    private readonly TaskCompletionSource _gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly ServiceProvider _services;
    private readonly TickerQCrumbRunner _runner;
    private TimeTickerEntity _added = new();
    private int _runs;

    public TickerQCrumbRunnerTests()
    {
        SetUpAdd(static () => { });
        _jobs.Setup(static jobs => jobs.DeleteAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(Succeeded());

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddTickerQ();
        services.AddCrumble();
        services.AddSingleton(_jobs.Object);
        services.AddSingleton(_store.Object);
        services.Configure<TickerQCrumbOptions>(options => options.RegisterCrumb(Key, TickerQCrumb.CreateWithOutput((_, _) => CountAsync(), isSingleAndSynchronized: true)));
        _services = services.BuildServiceProvider();
        _runner = _services.GetRequiredService<TickerQCrumbRunner>();
        _runner.Start();
    }

    private IFlowClient Flow => _services.GetRequiredService<IFlowClient>();

    public ValueTask DisposeAsync() => _services.DisposeAsync();

    [Fact]
    public async Task A_job_that_TickerQ_starts_twice_runs_its_crumb_once()
    {
        var call = Flow.ExecuteCrumbAsync<int>(Key);
        var first = _runner.RunAsync(Key, _added.Id);

        await _runner.RunAsync(Key, _added.Id);
        call.IsCompleted.ShouldBeFalse();
        VerifyDeletes(Times.Never());

        _gate.SetResult();
        await first;
        (await call).ShouldBe(1);
        VerifyDeletes(Times.Once());

        await _runner.RunAsync(Key, _added.Id);
        _runs.ShouldBe(1);
    }

    [Fact]
    public async Task A_call_whose_job_was_not_added_fails_and_never_runs()
    {
        _gate.SetResult();
        SetUpAdd(static () => throw new TimeoutException("The database is away."));
        _jobs.Setup(static jobs => jobs.DeleteAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ThrowsAsync(new TimeoutException("Still away."));

        var failure = await Should.ThrowAsync<InvalidOperationException>(() => Flow.StartCrumbAsync(Key));
        failure.Message.ShouldContain("The database is away.");

        // the job was stored all the same, and TickerQ finds it later
        _store.Setup(store => store.GetTimeTickerById(_added.Id, It.IsAny<CancellationToken>())).ReturnsAsync(_added);
        await _runner.RunAsync(Key, _added.Id);
        _runs.ShouldBe(0);
        VerifyDeletes(Times.Exactly(2));

        // and its place in the order is free again
        SetUpAdd(static () => { });
        var next = Flow.ExecuteCrumbAsync<int>(Key);
        await _runner.RunAsync(Key, _added.Id);
        (await next).ShouldBe(1);
        (await _runner.StopAsync(CancellationToken.None)).ShouldBe(0);
    }

    [Fact]
    public async Task A_call_goes_on_when_its_job_has_started_although_adding_it_failed()
    {
        Task? run = null;
        SetUpAdd(() =>
        {
            run = _runner.RunAsync(Key, _added.Id);
            throw new TimeoutException("The database is away.");
        });

        var call = Flow.ExecuteCrumbAsync<int>(Key);
        _gate.SetResult();

        (await call).ShouldBe(1);
        await run.ShouldNotBeNull();
    }

    [Fact]
    public async Task A_job_that_cannot_be_deleted_does_not_change_the_result()
    {
        _gate.SetResult();
        _jobs.Setup(static jobs => jobs.DeleteAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ThrowsAsync(new TimeoutException());

        var call = Flow.ExecuteCrumbAsync<int>(Key);
        await _runner.RunAsync(Key, _added.Id);

        (await call).ShouldBe(1);
        (await _runner.StopAsync(CancellationToken.None)).ShouldBe(0);
    }

    [Fact]
    public async Task A_job_is_not_a_part_of_the_transaction_of_the_caller()
    {
        _gate.SetResult();
        Transaction? seen = null;
        SetUpAdd(() => seen = Transaction.Current);

        using (new TransactionScope(TransactionScopeAsyncFlowOption.Enabled))
        {
            var current = Transaction.Current.ShouldNotBeNull();
            seen = current;
            await Flow.StartCrumbAsync(Key);
            Transaction.Current.ShouldBe(current);
        }

        seen.ShouldBeNull();
        await _runner.RunAsync(Key, _added.Id);
    }

    [Fact]
    public async Task A_crumb_can_be_called_when_the_transaction_of_the_caller_is_complete()
    {
        _gate.SetResult();

        // the scope ends with the method, so a call after Complete() is still in it
        using var scope = new TransactionScope(TransactionScopeAsyncFlowOption.Enabled);
        scope.Complete();
        var call = Flow.ExecuteCrumbAsync<int>(Key);
        await _runner.RunAsync(Key, _added.Id);

        (await call).ShouldBe(1);
        VerifyDeletes(Times.Once());
    }

    [Fact]
    public async Task A_call_that_does_not_get_its_turn_in_time_never_runs()
    {
        using var limit = new CancellationTokenSource();
        var first = Flow.ExecuteCrumbAsync<int>(Key);
        var firstRun = _runner.RunAsync(Key, _added.Id);
        Task<int> second;

        using (RunningCrumbContext.Enter(new CrumbExecutionContext { TurnLimit = limit.Token }))
        {
            second = Flow.ExecuteCrumbAsync<int>(Key);
        }

        var secondRun = _runner.RunAsync(Key, _added.Id);
        var third = Flow.ExecuteCrumbAsync<int>(Key);
        var thirdRun = _runner.RunAsync(Key, _added.Id);
        secondRun.IsCompleted.ShouldBeFalse();

        await limit.CancelAsync();
        (await Should.ThrowAsync<TimeoutException>(() => second.WaitAsync(Limit))).Message.ShouldContain(Key); // the text is not the one of the wait
        await secondRun;
        first.IsCompleted.ShouldBeFalse();

        _gate.SetResult();
        await Task.WhenAll(firstRun, thirdRun);
        (await first).ShouldBe(1);
        (await third).ShouldBe(2);
        (await _runner.StopAsync(CancellationToken.None)).ShouldBe(0);
    }

    /// <summary>All threads can be busy, so that TickerQ starts the job late, although nothing else holds the crumb up.</summary>
    [Fact]
    public async Task A_call_whose_job_starts_after_the_limit_never_runs()
    {
        using var limit = new CancellationTokenSource();
        _gate.SetResult();
        Task<int> call;

        using (RunningCrumbContext.Enter(new CrumbExecutionContext { TurnLimit = limit.Token }))
        {
            call = Flow.ExecuteCrumbAsync<int>(Key);
        }

        await limit.CancelAsync();
        await _runner.RunAsync(Key, _added.Id);

        await Should.ThrowAsync<TimeoutException>(() => call.WaitAsync(Limit));
        _runs.ShouldBe(0);
        (await _runner.StopAsync(CancellationToken.None)).ShouldBe(0);
    }

    [Fact]
    public async Task A_crumb_that_has_begun_goes_on_after_the_limit_of_its_turn()
    {
        using var limit = new CancellationTokenSource();
        Task<int> call;

        using (RunningCrumbContext.Enter(new CrumbExecutionContext { TurnLimit = limit.Token }))
        {
            call = Flow.ExecuteCrumbAsync<int>(Key);
        }

        var run = _runner.RunAsync(Key, _added.Id);
        await limit.CancelAsync();
        _gate.SetResult();

        await run;
        (await call).ShouldBe(1);
    }

    [Fact]
    public async Task Nothing_of_the_caller_flows_into_the_workers_of_TickerQ()
    {
        _gate.SetResult();
        var flowing = new AsyncLocal<string?> { Value = "of the caller" };
        Task<string?>? worker = null;
        string? inTheCall = null;
        SetUpAdd(() =>
        {
            inTheCall = flowing.Value;
            worker = Task.Run<string?>(() => flowing.Value);
        });

        await Flow.StartCrumbAsync(Key);

        inTheCall.ShouldBe("of the caller"); // such as its trace, for the command that stores the job
        (await worker.ShouldNotBeNull()).ShouldBeNull();
        flowing.Value.ShouldBe("of the caller");
        await _runner.RunAsync(Key, _added.Id);
    }

    [Fact]
    public async Task No_crumb_can_be_called_while_TickerQ_is_stopped()
    {
        var scheduler = _services.GetRequiredService<ITickerQTaskScheduler>();
        var state = _services.GetRequiredService<ICrumbHostState>();
        state.TakesCalls.ShouldBeTrue();

        scheduler.Freeze();
        state.TakesCalls.ShouldBeFalse();
        await Should.ThrowAsync<InvalidOperationException>(() => Flow.StartCrumbAsync(Key));
        _jobs.Verify(static jobs => jobs.AddAsync(It.IsAny<TimeTickerEntity>(), It.IsAny<CancellationToken>()), Times.Never());

        scheduler.Resume();
        state.TakesCalls.ShouldBeTrue();
    }

    private static TickerResult<TimeTickerEntity> Succeeded()
    {
        return (TickerResult<TimeTickerEntity>)Activator.CreateInstance(
            typeof(TickerResult<TimeTickerEntity>),
            BindingFlags.Instance | BindingFlags.NonPublic,
            binder: null,
            [1],
            culture: null)!;
    }

    private async Task<int> CountAsync()
    {
        await _gate.Task;
        return Interlocked.Increment(ref _runs);
    }

    private void SetUpAdd(Action onAdded)
    {
        _jobs.Setup(static jobs => jobs.AddAsync(It.IsAny<TimeTickerEntity>(), It.IsAny<CancellationToken>()))
            .Returns((TimeTickerEntity job, CancellationToken _) =>
            {
                _added = job;
                onAdded();
                return Task.FromResult(Succeeded());
            });
    }

    private void VerifyDeletes(Times times) => _jobs.Verify(jobs => jobs.DeleteAsync(_added.Id, It.IsAny<CancellationToken>()), times);
}
