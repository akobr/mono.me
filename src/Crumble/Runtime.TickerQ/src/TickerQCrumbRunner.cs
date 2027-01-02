using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Transactions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TickerQ.Utilities;
using TickerQ.Utilities.Entities;
using TickerQ.Utilities.Interfaces;
using TickerQ.Utilities.Interfaces.Managers;
using TickerQ.Utilities.Models;

namespace _42.Crumble;

/// <summary>
/// Runs the crumbs of this process as jobs of TickerQ. Each call and each start is one job, which has the context of the caller
/// and the input in its request, and is deleted when the crumb has ended. Use <see cref="IFlowClient"/> or a generated executor
/// to call a crumb.
/// </summary>
public sealed class TickerQCrumbRunner(
    ICrumbExecutorFactory executorFactory,
    IOptions<TickerQCrumbOptions> options,
    IOptions<TickerQCrumbSettings> settings,
    ITimeTickerManager<TimeTickerEntity> jobs,
    ITickerPersistenceProvider<TimeTickerEntity, CronTickerEntity> store,
    ITickerQTaskScheduler scheduler,
    ILogger<TickerQCrumbRunner> logger) : ICrumbHostState
{
    /// <summary>Marks the jobs of this host. A store can have jobs of another one, such as an earlier process.</summary>
    private readonly Guid _hostId = Guid.NewGuid();
    private readonly IReadOnlyDictionary<string, TickerQCrumb> _crumbs = options.Value.Crumbs;
    private readonly CrumbValues _values = new(settings.Value.SerializerOptions);
    private readonly CrumbCalls _calls = new(Math.Max(1, settings.Value.MaxRunningStarts));
    private volatile bool _isStarted;

    /// <summary>
    /// Whether crumbs can be called now from outside of one: after the start of the application until its stop, and while TickerQ
    /// runs.
    /// </summary>
    public bool TakesCalls => IsReady && !_calls.IsStopping;

    internal IEnumerable<string> CrumbKeys => _crumbs.Keys;

    /// <summary>Whether jobs can run now. TickerQ can be stopped while the application runs, for example in its dashboard.</summary>
    private bool IsReady => _isStarted && !scheduler.IsFrozen;

    /// <summary>From now on TickerQ knows the crumbs, so they can be called.</summary>
    internal void Start() => _isStarted = true;

    /// <summary>From now on it takes calls only of the crumbs that run, and of the events for what they have taken.</summary>
    internal void BeginStop() => _calls.BeginStop();

    /// <summary>
    /// Waits until all crumbs have ended, also the ones that still wait for their turn. It takes calls only of the crumbs that
    /// run, and none in the end.
    /// </summary>
    /// <returns>How many crumbs have not ended when <paramref name="cancellationToken"/> ends the wait.</returns>
    internal Task<int> StopAsync(CancellationToken cancellationToken) => _calls.StopAsync(cancellationToken);

    /// <summary>Calls a crumb and waits for its end.</summary>
    /// <param name="crumbKey">The key of the crumb.</param>
    /// <param name="inputType">The type of the input that the caller has, or <see langword="null"/> without one.</param>
    /// <param name="outputType">The type that the caller wants, or <see langword="null"/> when it drops the output.</param>
    /// <param name="input">The input.</param>
    /// <param name="contextProvider">Gives the context key of the caller.</param>
    internal async Task<object?> ExecuteAsync(
        string crumbKey,
        Type? inputType,
        Type? outputType,
        object? input,
        ICrumbExecutionContextProvider? contextProvider)
    {
        var crumb = Find(crumbKey, inputType, outputType);
        var call = await AddAsync(crumbKey, crumb, input, contextProvider, isAwaited: true, wantsOutput: outputType is not null);
        return await call.Result;
    }

    /// <summary>Starts a crumb and waits only until TickerQ has the job.</summary>
    /// <returns>The id of the run.</returns>
    internal async Task<string> StartAsync(string crumbKey, Type? inputType, object? input, ICrumbExecutionContextProvider? contextProvider)
    {
        var crumb = Find(crumbKey, inputType, outputType: null);
        var call = await AddAsync(crumbKey, crumb, input, contextProvider, isAwaited: false, wantsOutput: false);
        return call.Id.ToString("D");
    }

    /// <summary>
    /// Runs the crumb of a job that TickerQ has started. It never fails: a failure is in the log, and the one of a call goes to
    /// the caller. TickerQ can start a job twice, above all with a database, so only the first time counts.
    /// </summary>
    internal async Task RunAsync(string crumbKey, Guid id)
    {
        if (_calls.Find(id) is not { } call)
        {
            await DropAsync(crumbKey, id);
            return;
        }

        if (!_calls.TryBegin(call))
        {
            return;
        }

        try
        {
            await RunAsync(call);
        }
        catch (Exception exception)
        {
            // not from the crumb, whose failures its executor logs
            logger.LogError(exception, "Failed to run the job {Id} of the crumb {CrumbKey}", id, crumbKey);
            Complete(call, () => call.Fail(exception));
        }

        await DeleteAsync(id);
        _calls.Remove(id);
    }

    private TickerQCrumb Find(string crumbKey, Type? inputType, Type? outputType)
    {
        ArgumentNullException.ThrowIfNull(crumbKey);

        if (!_crumbs.TryGetValue(crumbKey, out var crumb))
        {
            throw new KeyNotFoundException(
                $"No crumb is registered under the key '{crumbKey}'. Call the generated AddCrumbs() of the library that declares the crumb.");
        }

        var takesInput = inputType is null ? crumb.InputType is null : crumb.InputType?.IsAssignableFrom(inputType) is true;
        var givesOutput = outputType is null || outputType == crumb.OutputType;

        return takesInput && givesOutput
            ? crumb
            : throw new InvalidCastException(
                $"The crumb '{crumbKey}' does not take this input or does not return this output: it takes {Describe(crumb.InputType)} and returns {Describe(crumb.OutputType)}, but the call has {Describe(inputType)} and wants {Describe(outputType)}.");

        static string Describe(Type? type) => type?.ToString() ?? "nothing";
    }

    /// <summary>Makes the job of a call. Everything that the order of the calls depends on happens before the first await.</summary>
    private async Task<CrumbCall> AddAsync(
        string crumbKey,
        TickerQCrumb crumb,
        object? input,
        ICrumbExecutionContextProvider? contextProvider,
        bool isAwaited,
        bool wantsOutput)
    {
        if (!IsReady)
        {
            throw new InvalidOperationException(
                $"The crumb '{crumbKey}' cannot run now. Crumbs run as jobs of TickerQ, from the start of the application to its stop, and while TickerQ itself is not stopped.");
        }

        var (request, inputType) = CreateRequest(crumbKey, crumb, input, contextProvider);
        var content = TickerHelper.CreateTickerRequest(request.ToBytes());
        var call = new CrumbCall(Guid.CreateVersion7(), crumbKey, crumb, request, inputType, isAwaited, wantsOutput)
        {
            TurnLimit = isAwaited && RunningCrumbContext.Current is CrumbExecutionContext caller ? caller.TurnLimit : CancellationToken.None,
        };

        try
        {
            _calls.Add(call);
        }
        catch (InvalidOperationException exception)
        {
            // also here, because a caller that does not await the call would never know
            logger.LogError(exception, "The crumb {CrumbKey} does not run under the context key {ContextKey}", crumbKey, call.ContextKey);
            throw;
        }

        if (await TryAddJobAsync(call, content) is { } failure && _calls.TryTakeBack(call))
        {
            await DeleteAsync(call.Id);
            _calls.Remove(call.Id);
            throw new InvalidOperationException(
                $"TickerQ did not take the job of the crumb '{crumbKey}'. Crumbs run only while the application does: {failure.Message}",
                failure);
        }

        return call;
    }

    private (CrumbJobRequest Request, Type? InputType) CreateRequest(
        string crumbKey,
        TickerQCrumb crumb,
        object? input,
        ICrumbExecutionContextProvider? contextProvider)
    {
        var caller = RunningCrumbContext.Current;
        var (json, type) = ((JsonElement?)null, crumb.InputType);

        if (input is not null)
        {
            (json, type, _) = _values.Write(input, crumb.InputType!, $"input of the crumb '{crumbKey}'");
        }

        var request = new CrumbJobRequest
        {
            HostId = _hostId,
            ContextKey = contextProvider?.ContextKey ?? CrumbExecutionContext.DefaultContextKey,
            Flags = [.. caller?.Flags ?? Enumerable.Empty<string>()],
            Properties = new Dictionary<string, object>(caller?.Properties ?? Enumerable.Empty<KeyValuePair<string, object>>(), StringComparer.Ordinal),
            Input = json,
            TraceParent = Activity.Current?.Id,
            TraceState = Activity.Current?.TraceStateString,
        };

        return (request, type);
    }

    private async Task<Exception?> TryAddJobAsync(CrumbCall call, byte[] content)
    {
        try
        {
            using var own = LeaveTransaction();
            Task<TickerResult<TimeTickerEntity>> adding;

            // a worker that TickerQ starts now would work in the trace of this caller, also for the jobs of others
            using (ExecutionContext.SuppressFlow())
            {
                // without the token of the caller, which would become the one of the job
                adding = jobs.AddAsync(
                    new TimeTickerEntity
                    {
                        Id = call.Id,
                        Function = call.CrumbKey,
                        Request = content,
                    },
                    CancellationToken.None);
            }

            var result = await adding;
            return result.IsSucceeded ? null : result.Exception ?? new InvalidOperationException("The job was not added.");
        }
        catch (Exception exception)
        {
            return exception;
        }
    }

    /// <summary>
    /// Deletes a job that no open call has. It does not run: TickerQ gives a job that was interrupted by the end of its process to
    /// the next one again, so the crumb could have done its work already, or a part of it.
    /// </summary>
    private async Task DropAsync(string crumbKey, Guid id)
    {
        try
        {
            if (await store.GetTimeTickerById(id, CancellationToken.None) is not { } job)
            {
                return; // the crumb has ended, and this is the second start of its job
            }

            if (GetHostId(job) is not { } hostId)
            {
                logger.LogError("The job {Id} of the crumb {CrumbKey} does not run, because no call made it. Use {FlowClient} to start a crumb", id, crumbKey, nameof(IFlowClient));
            }
            else if (hostId != _hostId)
            {
                // nothing says whether that process still lives, or how far the crumb has come
                logger.LogWarning("The crumb {CrumbKey} with the id {Id} is from another process and does not run here. When that process has ended, the crumb can be lost, or done in part or in whole. When it still runs, two instances share one store of TickerQ, which is not supported", crumbKey, id);
            }
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "The job {Id} of the crumb {CrumbKey} does not run, and it could not be read", id, crumbKey);
        }

        await DeleteAsync(id);
    }

    private static Guid? GetHostId(TimeTickerEntity job)
    {
        try
        {
            return job.Request is { Length: > 0 } content
                ? CrumbJobRequest.FromBytes(Encoding.UTF8.GetBytes(TickerHelper.ReadTickerRequestAsString(content))).HostId
                : null;
        }
        catch (Exception exception) when (exception is JsonException or NotSupportedException or InvalidDataException)
        {
            return null;
        }
    }

    private async Task RunAsync(CrumbCall call)
    {
        var request = call.Request;
        using var activity = Telemetry.ActivitySource.StartActivity("crumble.crumb.job", ActivityKind.Consumer, request.Trace);
        activity?.SetTag("crumbKey", call.CrumbKey);

        try
        {
            await call.Turn.WaitAsync(call.TurnLimit);

            // a turn that has come already is not late, but the job can be, when all threads are busy
            call.TurnLimit.ThrowIfCancellationRequested();
        }
        catch (OperationCanceledException)
        {
            activity?.SetStatus(ActivityStatusCode.Error, "The crumb could not begin in time.");
            Complete(call, () => call.Fail(new TimeoutException(
                $"The crumb '{call.CrumbKey}' does not run for this call, because it could not begin in time under the context key '{call.ContextKey}'. Other runs of it, or other jobs, held it up.")));
            return;
        }

        var input = request.Input is { } json ? _values.Read(json, call.InputType!) : null;
        var context = CreateContext(call.Id, request);
        object? output;

        try
        {
            output = await RunCrumbAsync(call, input, context);

            if (call.WantsOutput && output is not null)
            {
                // before the next crumb has its turn, which can change what this one gives back
                output = _values.Write(output, call.Crumb.OutputType!, $"output of the crumb '{call.CrumbKey}'").Copy;
            }
        }
        catch (Exception exception)
        {
            activity?.SetStatus(ActivityStatusCode.Error);
            Complete(call, () => call.Fail(exception));
            return;
        }

        Complete(call, () => call.Complete(output));
    }

    private static CrumbExecutionContext CreateContext(Guid id, CrumbJobRequest request)
    {
        using var activity = Telemetry.ActivitySource.StartActivity("crumble.crumb.context-creation");

        var context = new CrumbExecutionContext { Id = id, ContextKey = request.ContextKey };
        context.Flags.UnionWith(request.Flags);

        foreach (var (name, value) in request.Properties)
        {
            context.Properties.Add(name, value);
        }

        return context;
    }

    private async Task<object?> RunCrumbAsync(CrumbCall call, object? input, ICrumbExecutionContext context)
    {
        call.Enter(); // until the end of this method
        return await call.Crumb.Run(executorFactory, input, context);
    }

    /// <summary>Gives the turn to the next call before the caller goes on, which can make a call of the same crumb then.</summary>
    private void Complete(CrumbCall call, Action complete)
    {
        _calls.End(call);
        complete();
    }

    /// <summary>A store keeps each job that has ended, so without this it would grow for ever.</summary>
    private async Task DeleteAsync(Guid id)
    {
        try
        {
            using var own = LeaveTransaction();

            if (await jobs.DeleteAsync(id, CancellationToken.None) is { IsSucceeded: false, Exception: { } exception })
            {
                throw exception;
            }
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "The job {Id} has ended, but it could not be deleted", id);
        }
    }

    /// <summary>
    /// A database would make the job a part of the transaction of the caller. The crumb runs before its end, and the caller can
    /// wait for the crumb. This does not ask for the transaction, because that fails after the scope of the caller is complete.
    /// </summary>
    private static TransactionScope LeaveTransaction() => new(TransactionScopeOption.Suppress, TransactionScopeAsyncFlowOption.Enabled);
}
