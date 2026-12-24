namespace _42.Crumble;

/// <summary>
/// Records the executions of crumbs. The crumb waits for both records, a failure is logged and does not fail the crumb,
/// and <see cref="JournalGuard"/> limits the wait. The limit works only for a journal that waits asynchronously: one that
/// blocks its thread holds the crumb for as long as it blocks. A journal that cannot be created does fail the crumb, so
/// connect to the storage when you record, not in the constructor.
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
