namespace _42.Crumble;

/// <summary>
/// Gives the execution context of the crumb that runs in the current asynchronous flow: the object its executor
/// prepared, which the middleware, the tracer and the journal get too.
/// </summary>
/// <remarks>
/// <para>
/// Inside <see cref="RunningCrumbContext.Enter"/>, and so in the delegate of an event, it gives the context that was entered.
/// Without a running context, such as in a client or a test, each call of <see cref="GetExecutionContext"/> gives a new one,
/// and <see cref="ContextKey"/> is <see langword="null"/>, which means <see cref="CrumbExecutionContext.DefaultContextKey"/>.
/// </para>
/// <para>
/// An application that has a key of its own there, such as the tenant of a web request, derives its provider from this one
/// and overrides <see cref="GetContextKey"/>. So the key of a running context still comes first. A host can have a provider of
/// its own, which also takes the context of a call from outside a crumb. Where that matters, such as in an Orleans silo, derive
/// from the one of the host.
/// </para>
/// </remarks>
public class RunningCrumbExecutionContextProvider : ICrumbExecutionContextProvider
{
    public string? ContextKey => RunningCrumbContext.Current is { } running ? running.ContextKey : GetContextKey();

    public ICrumbExecutionContext GetExecutionContext() => RunningCrumbContext.Current ?? CreateContext();

    /// <summary>The key of the calls outside a running crumb.</summary>
    protected virtual string? GetContextKey() => null;

    /// <summary>Creates a context outside a running crumb, under the key of <see cref="GetContextKey"/>.</summary>
    protected virtual ICrumbExecutionContext CreateContext() => new CrumbExecutionContext
    {
        ContextKey = GetContextKey() ?? CrumbExecutionContext.DefaultContextKey,
    };
}
