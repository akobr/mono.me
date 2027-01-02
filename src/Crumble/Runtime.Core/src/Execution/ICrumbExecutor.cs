namespace _42.Crumble;

/// <summary>
/// Runs one crumb once, in a scope of services of its own. The code that the generator of a host writes creates one for
/// each run, and calls its methods in the order in which they are here.
/// </summary>
public interface ICrumbExecutor : IAsyncDisposable, IDisposable
{
    /// <summary>Gives the executor the context under which the crumb is created and runs.</summary>
    /// <param name="context">
    /// The context that the host made: with the key, the flags and the properties of the caller, and the id of this
    /// execution. Each run needs an id of its own, a GUID of version 7, also when it repeats one that failed.
    /// </param>
    void PrepareExecutionContext(ICrumbExecutionContext context);

    /// <summary>Creates the crumb from the services of this run.</summary>
    TCrumbInstance CreateCrumbInstance<TCrumbInstance>();

    /// <summary>Runs the middleware and the crumb, and reports the run to the log, the journal and the metrics.</summary>
    Task ExecuteCrumbWithMiddlewares(ICrumbInnerExecutionContext context, Func<Task> crumbAction);
}
