using Microsoft.Extensions.Logging;

namespace _42.Crumble;

public class DefaultCrumbTracer(
    IJournalClient journal,
    JournalGuard journalGuard,
    ILogger<ICrumbTracer> logger) : ICrumbTracer
{
    // a tracer belongs to one execution
    private bool _isBeginningRecorded;

    public void LogBeforeCrumbExecution(ICrumbInnerExecutionContext context)
    {
        // no operation
    }

    public void LogAfterCrumbExecution(ICrumbInnerExecutionContext context)
    {
        // no operation
    }

    public async Task LogBeforeMiddlewaresAsync(ICrumbInnerExecutionContext context)
    {
        _isBeginningRecorded = await TryRecordAsync("beginning", journal.EnrollBeginningOfCrumb, context);
    }

    public async Task LogAfterMiddlewaresAsync(ICrumbInnerExecutionContext context)
    {
        // a beginning that timed out can still be on its way, and an end must not overtake it
        if (_isBeginningRecorded)
        {
            await TryRecordAsync("end", journal.EnrollEndOfCrumb, context);
        }
    }

    public void LogException(Exception exception, ICrumbInnerExecutionContext context)
    {
        logger.LogError(
            exception,
            "Exception in crumb {CrumbKey} with Id {Id} and context {ContextKey}",
            context.CrumbKey,
            context.ExecutionContext.Id,
            context.ExecutionContext.ContextKey);
    }

    public void Dispose()
    {
        // no operation
    }

    private async Task<bool> TryRecordAsync(
        string part,
        Func<ICrumbInnerExecutionContext, Task> record,
        ICrumbInnerExecutionContext context)
    {
        try
        {
            await journalGuard.RecordAsync(() => record(context), LogLateFailure);
            return true;
        }
        catch (Exception exception)
        {
            logger.LogError(
                exception,
                "The journal failed to record the {Part} of the crumb {CrumbKey} with Id {Id} and context {ContextKey}",
                part,
                context.CrumbKey,
                context.ExecutionContext.Id,
                context.ExecutionContext.ContextKey);
            return false;
        }

        // the log has only the timeout so far, and this is its cause
        void LogLateFailure(Exception exception) => logger.LogWarning(
            exception,
            "The journal failed, after its time was up, to record the {Part} of the crumb {CrumbKey} with Id {Id} and context {ContextKey}",
            part,
            context.CrumbKey,
            context.ExecutionContext.Id,
            context.ExecutionContext.ContextKey);
    }
}
