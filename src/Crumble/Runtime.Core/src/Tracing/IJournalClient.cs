namespace _42.Crumble;

/// <summary>
/// Records the executions of crumbs. The crumb waits for both records, but not longer than
/// <see cref="DefaultCrumbTracer.JournalTimeout"/>, and a failure is logged and does not fail the crumb.
/// </summary>
public interface IJournalClient
{
    /// <summary>Records that the crumb is about to run. The crumb starts when the returned task is done.</summary>
    Task EnrollBeginningOfCrumb(ICrumbInnerExecutionContext context);

    /// <summary>
    /// Records how the crumb ended: it failed when <see cref="ICrumbInnerExecutionContext.Exception"/> is set. Called
    /// only when the beginning of the same execution has been recorded.
    /// </summary>
    Task EnrollEndOfCrumb(ICrumbInnerExecutionContext context);
}
