using _42.Platform.Exhibition.Director.Catalog;
using _42.Platform.Exhibition.Director.Hosting;
using _42.Platform.Exhibition.Director.Writing;

using Microsoft.Extensions.Options;

namespace _42.Platform.Exhibition.Director.Staging;

// The stage: one view of the platform that everyone shares, so one scenario plays at a time. A run writes the steps of
// its scenario, holds them for a while and puts them back.
//
// The Director remembers nothing between two processes and needs no store: every write of the catalog carries the
// value to restore, and a write that changes nothing writes nothing. So the start puts the whole catalog back, which
// also clears what a crash or a scale to zero left behind.
//
// All state is in this object, behind one lock. That is why the service runs with one replica.
internal sealed class StageDirector : IHostedService, IDisposable
{
    private readonly Lock _gate = new();
    private readonly StagePlan _plan;
    private readonly IStageWriter _writer;
    private readonly IRunIds _ids;
    private readonly TimeProvider _time;
    private readonly IHostApplicationLifetime _lifetime;
    private readonly ILogger<StageDirector> _logger;
    private readonly RunLimits _limits;

    // Cancelled when the service stops: it ends the preparation and the wait for its repeat.
    private readonly CancellationTokenSource _leaving = new();
    private readonly CancellationToken _leavingToken;

    // Cancelled when the grace period of the stop is over: it ends a run that could not be put back in time.
    private readonly CancellationTokenSource _gone = new();
    private readonly CancellationToken _goneToken;

    // The last runs, the newest first.
    private readonly List<RunView> _recent = [];

    // The scenarios that cannot be started until the next start of the service, with the reason.
    private readonly Dictionary<string, string> _resting = new(StringComparer.Ordinal);

    private StageState _state = StageState.Preparing;
    private StageRun? _run;

    // The stage stays live until then: a while after the last run or preparation ended.
    private DateTimeOffset? _liveUntil;

    // The platform answered 401 or 403: the machine may not write, so nothing can be played or put back.
    private bool _denied;
    private bool _stopping;

    // The repeat of the preparation is due and waits for a free stage.
    private bool _repeatDue;

    // What holds the stage now: the preparation or a run.
    private Task _work = Task.CompletedTask;
    private Task _repeat = Task.CompletedTask;
    private Task? _stop;
    private CancellationTokenRegistration _stoppingRegistration;
    private long _attempts;

    public StageDirector(
        StagePlan plan,
        IStageWriter writer,
        IRunIds ids,
        IOptions<DirectorLimitOptions> limits,
        TimeProvider time,
        IHostApplicationLifetime lifetime,
        ILogger<StageDirector> logger)
    {
        _plan = plan;
        _writer = writer;
        _ids = ids;
        _time = time;
        _lifetime = lifetime;
        _logger = logger;
        _limits = new RunLimits(limits.Value);
        _leavingToken = _leaving.Token;
        _goneToken = _gone.Token;
    }

    private enum ApplyOutcome
    {
        // Every step is as it should be.
        Applied,

        // The service stops; what was written is put back.
        Interrupted,

        // A step failed; the whole scenario is put back, the failed step too: a write can fail after it was stored.
        Failed,

        // The run failed before a step was sent, or the machine may not write: there is nothing to put back.
        FailedWithoutRestore,
    }

    // How many attempts of a write have been answered, or given up, since the start. A test waits on it to know that
    // the stage has taken an answer in.
    internal long Attempts => Interlocked.Read(ref _attempts);

    // The stage is Preparing until the catalog is put back for the first time. The start itself does not wait for
    // the platform: the service answers its catalog and its stage at once.
    public Task StartAsync(CancellationToken cancellationToken)
    {
        _stoppingRegistration = _lifetime.ApplicationStopping.Register(RefuseNewRuns);

        lock (_gate)
        {
            if (!_writer.IsReady)
            {
                _state = StageState.Free;
                _logger.LogWarning(
                    "The Director has no endpoint or no credential of the platform (STORYTELLER_ENDPOINT and a credential variable). "
                    + "It serves its catalog and answers every start of a run with PlatformUnavailable");

                return Task.CompletedTask;
            }

            var repeatAt = _time.GetUtcNow() + StageTiming.RepeatAfterStart;

            BeginPreparing();
            _repeat = Task.Run(() => WaitForRepeatAsync(repeatAt), CancellationToken.None);
        }

        return Task.CompletedTask;
    }

    // Refuses new runs and puts back the run on stage, whatever its state, for as long as the host waits. A second
    // call waits for the first: a host can be stopped by two hands at once, and the stage is put back once.
    public Task StopAsync(CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            return _stop ??= StopOnceAsync(cancellationToken);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            // a stop after this has nothing left to stop
            _stop ??= Task.CompletedTask;
        }

        _stoppingRegistration.Dispose();
        _leaving.Dispose();
        _gone.Dispose();
    }

    public StageView GetStage()
    {
        lock (_gate)
        {
            return BuildStage(_time.GetUtcNow());
        }
    }

    public ScenariosView GetScenarios()
    {
        lock (_gate)
        {
            var scenarios = _plan.Scenarios
                .Select(scenario => WhyUnavailable(scenario.Id) is { } reason
                    ? scenario.View with { Available = false, Unavailable = reason }
                    : scenario.View)
                .ToList();

            return new ScenariosView(_plan.Target, scenarios, _time.GetUtcNow());
        }
    }

    // visitor: who starts the run, as the salted hash of the subject.
    public StartResult Start(string? scenarioId, string visitor)
    {
        lock (_gate)
        {
            var scenario = _plan.Find(scenarioId);

            if (scenario is null)
            {
                return new StartResult(StartStatus.ScenarioNotFound);
            }

            if (_stopping)
            {
                return new StartResult(StartStatus.PlatformUnavailable, Detail: StageTexts.Leaving);
            }

            if (!_writer.IsReady || _denied)
            {
                return new StartResult(StartStatus.PlatformUnavailable, Detail: WhyUnavailable(scenario.Id));
            }

            var now = _time.GetUtcNow();

            if (_state != StageState.Free)
            {
                return new StartResult(StartStatus.StageBusy, Stage: BuildStage(now));
            }

            if (WhyUnavailable(scenario.Id) is { } reason)
            {
                return new StartResult(StartStatus.ScenarioUnavailable, Detail: reason);
            }

            if (_limits.Check(visitor, scenario.Id, now) is { } refusal)
            {
                return new StartResult(StartStatus.Limited, Limit: refusal);
            }

            _limits.Record(visitor, scenario.Id, now);

            var run = new StageRun(_ids.Next(), scenario, visitor, now);
            _run = run;
            _state = StageState.Busy;
            _work = Task.Run(() => PlayAsync(run), CancellationToken.None);

            _logger.LogInformation("Run {Run} of {Scenario} started", run.Id, scenario.Id);
            return new StartResult(StartStatus.Started, Run: run.ToView());
        }
    }

    // Ends the hold of the run before its time, for the visitor who started it.
    public RestoreResult Restore(string runId, string visitor)
    {
        lock (_gate)
        {
            if (_run is null || !string.Equals(_run.Id, runId, StringComparison.Ordinal))
            {
                // not on stage: it is over, or it never was
                return new RestoreResult(RestoreStatus.NotApplied);
            }

            if (!string.Equals(_run.Owner, visitor, StringComparison.Ordinal))
            {
                return new RestoreResult(RestoreStatus.NotYours);
            }

            if (_run.State != RunState.Applied)
            {
                return new RestoreResult(RestoreStatus.NotApplied);
            }

            _run.State = RunState.Restoring;
            _run.Restoring = true;
            _run.EndHold();

            return new RestoreResult(RestoreStatus.Accepted, _run.ToView());
        }
    }

    // What a step's answer means for the run; null when it is what the step asks for.
    private static string? Judge(ScenarioStep step, WriteVerdict verdict)
    {
        return verdict switch
        {
            WriteVerdict.Accepted => step.Outcome == StepOutcome.Accepted ? null : RunErrorView.StepNotRefused,
            WriteVerdict.Refused => step.Outcome == StepOutcome.Refused ? null : RunErrorView.StepRejected,
            WriteVerdict.Denied => RunErrorView.PlatformDenied,
            WriteVerdict.Rejected => RunErrorView.StepRejected,
            _ => RunErrorView.PlatformUnavailable,
        };
    }

    private async Task StopOnceAsync(CancellationToken cancellationToken)
    {
        Task work;
        Task repeat;

        lock (_gate)
        {
            _stopping = true;
            _run?.EndHold();
            work = _work;
            repeat = _repeat;
        }

        await _leaving.CancelAsync();

        using var registration = cancellationToken.Register(() => _gone.Cancel());

        try
        {
            await Task.WhenAll(work, repeat).WaitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            _logger.LogWarning("The Director stopped before the stage was put back. The next start restores the catalog");
        }
    }

    // Before any hosted service stops: the web server still takes requests for a moment.
    private void RefuseNewRuns()
    {
        lock (_gate)
        {
            _stopping = true;
        }
    }

    // Inside the lock. The stage is live while a run or a preparation holds it and for a while after either: both
    // write to the stage, and the applications show a write soon only while they read at their fast pace. A stage
    // that was live only for a run would leave what a start of the Director puts back to their idle pace.
    private StageView BuildStage(DateTimeOffset now)
    {
        var live = _run is not null || _state == StageState.Preparing || (_liveUntil is { } until && now < until);
        return new StageView(_state, live, _run?.ToView(), _recent.ToList(), now);
    }

    // Inside the lock.
    private string? WhyUnavailable(string scenarioId)
    {
        if (!_writer.IsReady)
        {
            return StageTexts.NoMachine;
        }

        return _denied ? StageTexts.Denied : _resting.GetValueOrDefault(scenarioId);
    }

    // Inside the lock.
    private void BeginPreparing()
    {
        _state = StageState.Preparing;
        _work = Task.Run(PrepareAsync, CancellationToken.None);
    }

    // Inside the lock.
    private void BeginRepeatIfDue()
    {
        if (_repeatDue && !_stopping)
        {
            _repeatDue = false;
            BeginPreparing();
        }
    }

    // At a new revision the old process may still write after this one has prepared the stage. So the catalog is put
    // back once more, when the old process is surely gone, and at a moment when no run is on stage.
    private async Task WaitForRepeatAsync(DateTimeOffset due)
    {
        try
        {
            await WaitUntilAsync(due, _leavingToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        lock (_gate)
        {
            if (_stopping)
            {
                return;
            }

            if (_state == StageState.Free)
            {
                BeginPreparing();
            }
            else
            {
                _repeatDue = true;
            }
        }
    }

    private async Task PrepareAsync()
    {
        var denied = false;

        try
        {
            denied = !await RestoreCatalogAsync(_leavingToken);
        }
        catch (OperationCanceledException) when (_leaving.IsCancellationRequested)
        {
            // The service stops. Its next start prepares the stage again.
        }
        catch (Exception exception)
        {
            _logger.LogCritical(exception, "The preparation of the stage failed");
        }
        finally
        {
            lock (_gate)
            {
                _denied = denied;
                _state = StageState.Free;
                _liveUntil = _time.GetUtcNow() + StageTiming.LiveAfterWork;
                BeginRepeatIfDue();
            }
        }
    }

    // The baseline, then the restore of every scenario. A write that the platform does not answer is sent until it
    // does, so the stage stays Preparing while the platform is away. False when the machine may not write.
    private async Task<bool> RestoreCatalogAsync(CancellationToken cancellationToken)
    {
        foreach (var write in _plan.Baseline)
        {
            var answer = await SendAsync(write, keepTrying: true, onAttempt: null, cancellationToken);

            if (answer.Verdict == WriteVerdict.Denied)
            {
                _logger.LogError("The platform does not let the Director write ({Status}). The stage is closed", answer.Status);
                return false;
            }

            if (answer.Verdict != WriteVerdict.Accepted)
            {
                _logger.LogError("The platform turned a write of the baseline down: {Method} {Path} answered {Status} {Code}", write.Method, write.Path, answer.Status, answer.Code);
            }
        }

        foreach (var scenario in _plan.Scenarios)
        {
            var (outcome, _) = await RestoreScenarioAsync(scenario, keepTrying: true, onAttempt: null, cancellationToken);

            if (outcome == RestoreOutcome.Denied)
            {
                _logger.LogError("The platform does not let the Director write. The stage is closed");
                return false;
            }

            if (outcome == RestoreOutcome.Rejected)
            {
                lock (_gate)
                {
                    Rest(scenario);
                }
            }
        }

        _logger.LogInformation("The stage is prepared: the baseline and {Count} scenarios are put back", _plan.Scenarios.Count);
        return true;
    }

    private async Task PlayAsync(StageRun run)
    {
        try
        {
            var applied = await ApplyAsync(run);

            if (applied == ApplyOutcome.Applied)
            {
                await HoldAsync(run);
            }

            if (applied != ApplyOutcome.FailedWithoutRestore)
            {
                await RestoreAsync(run);
            }
        }
        catch (OperationCanceledException) when (_gone.IsCancellationRequested)
        {
            _logger.LogWarning("Run {Run} of {Scenario} was cut off before it was put back", run.Id, run.Scenario.Id);
        }
        catch (Exception exception)
        {
            _logger.LogCritical(exception, "Run {Run} of {Scenario} broke", run.Id, run.Scenario.Id);

            lock (_gate)
            {
                Fail(run, step: null, RunErrorView.PlatformUnavailable);
            }
        }
        finally
        {
            Finish(run);
        }
    }

    private async Task<ApplyOutcome> ApplyAsync(StageRun run)
    {
        // First the restore of the scenario: it heals a stage that is off its baseline, so the run starts from the
        // values that its effects name. On a clean stage it writes nothing.
        var (healed, _) = await RestoreScenarioAsync(run.Scenario, keepTrying: false, onAttempt: null, _goneToken);

        if (healed != RestoreOutcome.Done)
        {
            lock (_gate)
            {
                switch (healed)
                {
                    case RestoreOutcome.Denied:
                        _denied = true;
                        Fail(run, step: null, RunErrorView.PlatformDenied);
                        break;

                    case RestoreOutcome.Rejected:
                        Rest(run.Scenario);
                        Fail(run, step: null, RunErrorView.StageNotReset);
                        break;

                    default:
                        Fail(run, step: null, RunErrorView.PlatformUnavailable);
                        break;
                }
            }

            return ApplyOutcome.FailedWithoutRestore;
        }

        foreach (var step in run.Steps)
        {
            lock (_gate)
            {
                if (_stopping)
                {
                    return ApplyOutcome.Interrupted;
                }

                step.State = StepState.Sending;
            }

            var refusal = step.Plan.Step.Outcome == StepOutcome.Refused;
            var answer = await SendAsync(
                step.Plan.Apply,
                keepTrying: false,
                (attempt, attempts) =>
                {
                    lock (_gate)
                    {
                        step.Apply = WriteRecordView.From(attempt, attempts, withMessage: refusal && attempt.Verdict == WriteVerdict.Refused);
                    }
                },
                _goneToken);

            var error = Judge(step.Plan.Step, answer.Verdict);

            lock (_gate)
            {
                if (error is null)
                {
                    step.State = StepState.Done;
                    continue;
                }

                step.State = StepState.Failed;
                Fail(run, step.Plan.Step.Id, error);

                switch (error)
                {
                    case RunErrorView.PlatformDenied:
                        _denied = true;
                        return ApplyOutcome.FailedWithoutRestore;

                    case RunErrorView.StepRejected or RunErrorView.StepNotRefused:
                        // the platform is not what the catalog takes it for: playing it again would fail again
                        Rest(run.Scenario);
                        break;
                }
            }

            return ApplyOutcome.Failed;
        }

        lock (_gate)
        {
            var now = _time.GetUtcNow();
            run.State = RunState.Applied;
            run.AppliedAt = now;
            run.RestoresAt = now + run.Scenario.Hold;
        }

        _logger.LogInformation("Run {Run} of {Scenario} is applied", run.Id, run.Scenario.Id);
        return ApplyOutcome.Applied;
    }

    // Until the time of the restore, or until the visitor or the stop of the service ends the hold.
    private async Task HoldAsync(StageRun run)
    {
        DateTimeOffset until;

        lock (_gate)
        {
            until = run.RestoresAt ?? _time.GetUtcNow();
        }

        using var hold = CancellationTokenSource.CreateLinkedTokenSource(_goneToken);
        var due = WaitUntilAsync(until, hold.Token);

        await Task.WhenAny(due, run.HoldEnded);
        await hold.CancelAsync();

        try
        {
            await due;
        }
        catch (OperationCanceledException)
        {
            // the hold ended before its time
        }

        _goneToken.ThrowIfCancellationRequested();
    }

    // The restore of every step, the last one first. A restore that gets no answer is sent again for as long as the
    // stage stays busy: a stage that is left changed would be wrong for every visitor after this one.
    private async Task RestoreAsync(StageRun run)
    {
        lock (_gate)
        {
            if (run.State != RunState.Failed)
            {
                run.State = RunState.Restoring;
            }

            run.Restoring = true;
        }

        var (outcome, rejectedStep) = await RestoreScenarioAsync(
            run.Scenario,
            keepTrying: true,
            (step, attempt, attempts) =>
            {
                lock (_gate)
                {
                    run.Find(step).Restore = WriteRecordView.From(attempt, attempts, withMessage: false);
                }
            },
            _goneToken);

        lock (_gate)
        {
            run.Restoring = false;

            switch (outcome)
            {
                case RestoreOutcome.Done:
                    run.RestoredAt = _time.GetUtcNow();

                    if (run.State == RunState.Restoring)
                    {
                        run.State = RunState.Restored;
                    }

                    break;

                case RestoreOutcome.Denied:
                    _denied = true;
                    Fail(run, step: null, RunErrorView.PlatformDenied);
                    break;

                default:
                    Rest(run.Scenario);
                    Fail(run, rejectedStep, RunErrorView.RestoreRejected);
                    break;
            }
        }
    }

    // The run leaves the stage and is the first of the recent ones.
    private void Finish(StageRun run)
    {
        lock (_gate)
        {
            run.Restoring = false;

            _recent.Insert(0, run.ToView());

            if (_recent.Count > StageTiming.RecentRuns)
            {
                _recent.RemoveRange(StageTiming.RecentRuns, _recent.Count - StageTiming.RecentRuns);
            }

            _run = null;
            _state = StageState.Free;
            _liveUntil = _time.GetUtcNow() + StageTiming.LiveAfterWork;

            _logger.LogInformation("Run {Run} of {Scenario} ended as {State} {Error}", run.Id, run.Scenario.Id, run.State, run.Error?.Code);
            BeginRepeatIfDue();
        }
    }

    // Inside the lock. The first error of a run stays: it is the reason, what follows is the consequence.
    private void Fail(StageRun run, string? step, string code)
    {
        run.State = RunState.Failed;
        run.Error ??= RunErrorView.Create(step, code);
    }

    // Inside the lock. The scenario cannot be started until the next start of the service.
    private void Rest(ScenarioPlan scenario)
    {
        if (_resting.TryAdd(scenario.Id, StageTexts.Resting))
        {
            _logger.LogError("The scenario {Scenario} is unavailable until the next start: the platform turned one of its writes down", scenario.Id);
        }
    }

    // The restore of every step that has one, the last step first. A restore that the platform turns down does not
    // stop the others; a machine that may not write stops everything. With the outcome comes the step whose restore
    // was turned down.
    private async Task<(RestoreOutcome Outcome, string? RejectedStep)> RestoreScenarioAsync(
        ScenarioPlan scenario,
        bool keepTrying,
        Action<StepPlan, WriteAttempt, int>? onAttempt,
        CancellationToken cancellationToken)
    {
        var outcome = RestoreOutcome.Done;
        string? rejectedStep = null;

        for (var index = scenario.Steps.Count - 1; index >= 0; index--)
        {
            var step = scenario.Steps[index];

            if (step.Restore is null)
            {
                continue;
            }

            var answer = await SendAsync(
                step.Restore,
                keepTrying,
                onAttempt is null ? null : (attempt, attempts) => onAttempt(step, attempt, attempts),
                cancellationToken);

            switch (answer.Verdict)
            {
                case WriteVerdict.Accepted:
                    break;

                case WriteVerdict.Denied:
                    return (RestoreOutcome.Denied, null);

                case WriteVerdict.Transient:
                    return (RestoreOutcome.Unanswered, null);

                default:
                    _logger.LogError(
                        "The platform turned the restore of {Scenario}/{Step} down: {Method} {Path} answered {Status} {Code}",
                        scenario.Id,
                        step.Step.Id,
                        step.Restore.Method,
                        step.Restore.Path,
                        answer.Status,
                        answer.Code);

                    outcome = RestoreOutcome.Rejected;
                    rejectedStep ??= step.Step.Id;
                    break;
            }
        }

        return (outcome, rejectedStep);
    }

    // Sends a write until it has an answer that lasts. An attempt without one (a network error, a timeout, 408, 429,
    // 5xx) is sent again twice at once, after a short wait each. keepTrying then sends it again at the pace of a
    // restore, until the caller is cancelled; without it the last attempt is the answer.
    private async Task<WriteAttempt> SendAsync(PlannedWrite write, bool keepTrying, Action<WriteAttempt, int>? onAttempt, CancellationToken cancellationToken)
    {
        for (var attempts = 1; ; attempts++)
        {
            var attempt = await _writer.SendAsync(write, cancellationToken);
            onAttempt?.Invoke(attempt, attempts);
            Interlocked.Increment(ref _attempts);

            if (attempt.Verdict != WriteVerdict.Transient)
            {
                return attempt;
            }

            TimeSpan wait;

            if (attempts <= StageTiming.RetryBackoff.Count)
            {
                wait = StageTiming.RetryBackoff[attempts - 1];
            }
            else if (keepTrying)
            {
                wait = StageTiming.RestoreRetryInterval;
            }
            else
            {
                return attempt;
            }

            // from the moment the answer came, not from now: the wait is the same whenever this line runs
            await WaitUntilAsync(attempt.EndedAt + wait, cancellationToken);
        }
    }

    // Waits for a moment of the service's clock, not for a duration: whoever moves the clock in between is not waited
    // for twice.
    private async Task WaitUntilAsync(DateTimeOffset due, CancellationToken cancellationToken)
    {
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var remaining = due - _time.GetUtcNow();

            if (remaining <= TimeSpan.Zero)
            {
                return;
            }

            await Task.Delay(remaining, _time, cancellationToken);
        }
    }
}
