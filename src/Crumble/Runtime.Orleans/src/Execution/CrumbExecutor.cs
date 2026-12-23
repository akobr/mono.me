using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Orleans;

namespace _42.Crumble;

public class CrumbExecutor(AsyncServiceScope scope) : ICrumbExecutor
{
    private readonly AsyncServiceScope _scope = scope;
    private readonly IServiceProvider _services = scope.ServiceProvider;

    // taken now, because it also logs a failure of the scope to close
    private readonly ILogger? _logger = scope.ServiceProvider.GetService<ILogger<CrumbExecutor>>();
    private ICrumbExecutionContext? _context;

    // the last failure that is in the log with the id of the execution
    private Exception? _reported;

    public async ValueTask DisposeAsync()
    {
        try
        {
            await _scope.DisposeAsync();
        }
        catch (Exception exception)
        {
            LogUntracedFailure(exception, "dispose the services of the crumb");
            throw;
        }
    }

    public void Dispose()
    {
        _scope.Dispose();
    }

    /// <summary>
    /// Creates the context of the crumb: the key is the grain key, and the flags and properties come from the Orleans
    /// request context, which carries them from the calling crumb.
    /// </summary>
    public ICrumbExecutionContext PrepareExecutionContext(Grain crumbGrain, Guid? executionId = null)
    {
        using var activity = Telemetry.ActivitySource.StartActivity("crumble.crumb.context-creation");
        var contextKey = crumbGrain.GetPrimaryKeyString();

        // TODO: [P2] work with flags and properties in a better way if possible
        var context = OrleansCrumbExecutionContext.FromRequestContext(executionId);
        context.ContextKey = contextKey;
        _context = context;
        return context;
    }

    /// <summary>
    /// Creates the crumb while its context is the running one, so what its constructor gets, such as a volume client,
    /// is made for that context.
    /// </summary>
    public TCrumbInstance CreateCrumbInstance<TCrumbInstance>()
    {
        var context = _context ?? throw new InvalidOperationException(
            $"Call {nameof(PrepareExecutionContext)} before {nameof(CreateCrumbInstance)}, so that the crumb gets its context.");

        using var activity = Telemetry.ActivitySource.StartActivity("crumble.crumb.instantiation");
        using var running = RunningCrumbContext.Enter(context);

        return Prepare(
            $"create the crumb class {typeof(TCrumbInstance)}",
            () => ActivatorUtilities.GetServiceOrCreateInstance<TCrumbInstance>(_services));
    }

    /// <summary>
    /// Runs the middleware and the crumb while the context of <paramref name="context"/> is the running one. The
    /// crumb's generated executors, the middleware and the tracer see it, and so does any work the crumb starts.
    /// </summary>
    public async Task ExecuteCrumbWithMiddlewares(ICrumbInnerExecutionContext context, Func<Task> crumbAction)
    {
        try
        {
            await ExecuteWithTracer(context, crumbAction);
        }
        catch (Exception exception) when (exception != _reported)
        {
            LogUntracedFailure(exception, $"trace the crumb {context.CrumbKey}");
            throw;
        }
    }

    private async Task ExecuteWithTracer(ICrumbInnerExecutionContext context, Func<Task> crumbAction)
    {
        using var running = RunningCrumbContext.Enter(context.ExecutionContext);
        using var activity = Telemetry.ActivitySource.StartActivity("crumble.crumb.execution");
        var stopwatch = new PhaseStopwatch();

        using var logger = Prepare(
            $"create the tracer of the crumb {context.CrumbKey}",
            _services.GetRequiredService<ICrumbTracer>);

        var middlewaresChain = Prepare(
            $"create the middleware of the crumb {context.CrumbKey}",
            () => _services.GetRequiredService<IMiddlewaresProvider>().GetChainOfMiddlewares(RunCrumb));

        Telemetry.CrumbDurationMs.Record(stopwatch.SplitMs(), new KeyValuePair<string, object?>("phase", "preparation"));

        try
        {
            await logger.LogBeforeMiddlewaresAsync(context);

            // TODO: [P2] do telemetry and span per each middleware
            await middlewaresChain.Process(context);
        }
        catch (Exception exception)
        {
            context.Exception ??= exception; // the crumb's own failure stays, the journal gets one of the middleware too

            if (exception != _reported)
            {
                Report(exception, logger, context);
            }

            throw;
        }
        finally
        {
            Telemetry.CrumbDurationMs.Record(stopwatch.ElapsedMs(), new KeyValuePair<string, object?>("phase", "total"));
            CountRun(isSuccess: context.Exception is null); // before the journal, whose failure is not one of the crumb
            await logger.LogAfterMiddlewaresAsync(context);
        }

        async Task RunCrumb(ICrumbInnerExecutionContext ctx)
        {
            var stopwatch = Stopwatch.StartNew();

            try
            {
                context.Exception = null; // a middleware can run the crumb again after a failure
                logger.LogBeforeCrumbExecution(ctx);
                await crumbAction();
            }
            catch (Exception exception)
            {
                context.Exception = exception; // first, so the journal knows of it also when the tracer fails
                Report(exception, logger, ctx);
                throw;
            }
            finally
            {
                Telemetry.CrumbDurationMs.Record(stopwatch.ElapsedMilliseconds, new KeyValuePair<string, object?>("phase", "execution"));
                logger.LogAfterCrumbExecution(ctx);
            }
        }
    }

    /// <summary>Called exactly once for each run of a crumb, also when the crumb itself never starts.</summary>
    private static void CountRun(bool isSuccess)
    {
        Telemetry.Crumbs.Add(1, new KeyValuePair<string, object?>("outcome", isSuccess ? "success" : "failure"));
    }

    /// <summary>
    /// Does one step of the preparation of a run. A failure ends the run before its pipeline starts, so it is counted
    /// here.
    /// </summary>
    private T Prepare<T>(string step, Func<T> run)
    {
        try
        {
            return run();
        }
        catch (Exception exception)
        {
            CountRun(isSuccess: false);
            LogUntracedFailure(exception, step);
            throw;
        }
    }

    /// <summary>Gives a failure to the tracer. When the tracer fails with it, the failure is still logged.</summary>
    private void Report(Exception failure, ICrumbTracer tracer, ICrumbInnerExecutionContext context)
    {
        try
        {
            tracer.LogException(failure, context);
            _reported = failure;
        }
        catch
        {
            LogUntracedFailure(failure, $"run the crumb {context.CrumbKey}");
            throw;
        }
    }

    /// <summary>
    /// Logs a failure outside of what the crumb's tracer sees. The caller of a crumb that was only started has nothing
    /// but the id of the execution, so each failure must be found by it.
    /// </summary>
    private void LogUntracedFailure(Exception exception, string step)
    {
        _logger?.LogError(
            exception,
            "Failed to {Step} for the execution {Id} and context {ContextKey}",
            step,
            _context?.Id,
            _context?.ContextKey);
        _reported = exception;
    }
}
