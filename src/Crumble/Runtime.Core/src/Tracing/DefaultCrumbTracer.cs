using Microsoft.Extensions.Logging;

namespace _42.Crumble;

public class DefaultCrumbTracer(
    IJournalClient journal,
    ILogger<ICrumbTracer> logger) : ICrumbTracer
{
    // a tracer belongs to one execution
    private bool _isBeginningRecorded;

    /// <summary>
    /// Gets how long a crumb waits for one record of the journal. A longer wait counts as a failure of the journal, so
    /// that storage that does not answer cannot hold the crumb until its caller times out.
    /// </summary>
    public TimeSpan JournalTimeout { get; init; } = TimeSpan.FromSeconds(5);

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
            await record(context).WaitAsync(JournalTimeout);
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
    }
}
