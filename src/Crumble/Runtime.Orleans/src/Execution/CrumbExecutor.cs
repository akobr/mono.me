using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Orleans;

namespace _42.Crumble;

public class CrumbExecutor(AsyncServiceScope scope) : ICrumbExecutor
{
    private readonly AsyncServiceScope _scope = scope;
    private readonly IServiceProvider _services = scope.ServiceProvider;
    private ICrumbExecutionContext? _context;

    public ValueTask DisposeAsync()
    {
        return _scope.DisposeAsync();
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
    /// is made for that context. A failure is logged here, because the crumb's tracer starts only once there is a crumb,
    /// and the caller of a crumb that was only started never sees it.
    /// </summary>
    public TCrumbInstance CreateCrumbInstance<TCrumbInstance>()
    {
        var context = _context ?? throw new InvalidOperationException(
            $"Call {nameof(PrepareExecutionContext)} before {nameof(CreateCrumbInstance)}, so that the crumb gets its context.");

        using var activity = Telemetry.ActivitySource.StartActivity("crumble.crumb.instantiation");
        using var running = RunningCrumbContext.Enter(context);

        try
        {
            return ActivatorUtilities.GetServiceOrCreateInstance<TCrumbInstance>(_services);
        }
        catch (Exception exception)
        {
            _services.GetService<ILogger<CrumbExecutor>>()?.LogError(
                exception,
                "The crumb class {CrumbClass} could not be created for the execution {Id} and context {ContextKey}",
                typeof(TCrumbInstance),
                context.Id,
                context.ContextKey);

            throw;
        }
    }

    /// <summary>
    /// Runs the middleware and the crumb while the context of <paramref name="context"/> is the running one. The
    /// crumb's generated executors, the middleware and the tracer see it, and so does any work the crumb starts.
    /// </summary>
    public async Task ExecuteCrumbWithMiddlewares(ICrumbInnerExecutionContext context, Func<Task> crumbAction)
    {
        using var running = RunningCrumbContext.Enter(context.ExecutionContext);
        using var activity = Telemetry.ActivitySource.StartActivity("crumble.crumb.execution");
        var stopwatch = new PhaseStopwatch();
        var middlewaresProvider = _services.GetRequiredService<IMiddlewaresProvider>();
        using var logger = _services.GetRequiredService<ICrumbTracer>();
        Exception? crumbException = null;

        var middlewaresChain = middlewaresProvider.GetChainOfMiddlewares(async ctx =>
        {
            var stopwatch = Stopwatch.StartNew();

            try
            {
                logger.LogBeforeCrumbExecution(ctx);
                await crumbAction();
                Telemetry.Crumbs.Add(1, new KeyValuePair<string, object?>("outcome", "success"));
            }
            catch (Exception exception)
            {
                Telemetry.Crumbs.Add(1, new KeyValuePair<string, object?>("outcome", "failure"));
                logger.LogException(exception, ctx);
                crumbException = exception;
                context.Exception = exception;
                throw;
            }
            finally
            {
                Telemetry.Crumbs.Add(1, new KeyValuePair<string, object?>("component", "engine"));
                Telemetry.CrumbDurationMs.Record(stopwatch.ElapsedMilliseconds, new KeyValuePair<string, object?>("phase", "execution"));
                logger.LogAfterCrumbExecution(ctx);
            }
        });

        Telemetry.CrumbDurationMs.Record(stopwatch.SplitMs(), new KeyValuePair<string, object?>("phase", "preparation"));

        try
        {
            logger.LogBeforeMiddlewares(context);
            // TODO: [P2] do telemetry and span per each middleware
            await middlewaresChain.Process(context);
        }
        catch (Exception exception)
        {
            if (crumbException != exception)
            {
                logger.LogException(exception, context);
            }

            throw;
        }
        finally
        {
            Telemetry.CrumbDurationMs.Record(stopwatch.ElapsedMs(), new KeyValuePair<string, object?>("phase", "total"));
            logger.LogAfterMiddlewares(context);
        }
    }
}
