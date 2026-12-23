namespace _42.Crumble;

/// <summary>
/// Follows one execution of a crumb. The executor creates a tracer for each execution and disposes it at the end.
/// </summary>
public interface ICrumbTracer : IDisposable
{
    void LogBeforeCrumbExecution(ICrumbInnerExecutionContext context);

    void LogAfterCrumbExecution(ICrumbInnerExecutionContext context);

    /// <summary>Called before the middleware and the crumb, which start when the returned task is done.</summary>
    Task LogBeforeMiddlewaresAsync(ICrumbInnerExecutionContext context);

    /// <summary>
    /// Called after the middleware and the crumb, also when they failed. The caller of the crumb gets the answer when
    /// the returned task is done.
    /// </summary>
    Task LogAfterMiddlewaresAsync(ICrumbInnerExecutionContext context);

    void LogException(Exception exception, ICrumbInnerExecutionContext context);
}
