namespace _42.Crumble;

/// <summary>
/// Gives the execution context of the crumb that runs in the current asynchronous flow: the object its executor
/// prepared, which the middleware, the tracer and the journal get too.
/// </summary>
/// <remarks>
/// Outside a running crumb, such as in a client, a test or a grain that is not a crumb, <see cref="ContextKey"/> is
/// <see langword="null"/>, which generated executors take as <c>"default"</c>, and each call of
/// <see cref="GetExecutionContext"/> gives a new context with the key <c>"default"</c> and the flags and properties of
/// the current Orleans request context.
/// </remarks>
public class OrleansCrumbExecutionContextProvider : ICrumbExecutionContextProvider
{
    public string? ContextKey => RunningCrumbContext.Current?.ContextKey;

    public ICrumbExecutionContext GetExecutionContext()
    {
        return RunningCrumbContext.Current ?? OrleansCrumbExecutionContext.FromRequestContext();
    }
}
