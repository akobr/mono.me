namespace _42.Crumble;

/// <summary>
/// The execution context under which the code in the current asynchronous flow runs. <see cref="CrumbExecutor"/> makes a
/// crumb's context the running one while it creates the crumb and while it runs the middleware and the crumb. An event does
/// it with the context that it starts a crumb under, and so can an application outside of a crumb.
/// </summary>
/// <remarks>
/// <para>
/// A crumb that is called or started gets the flags and properties of the running context, and its key when the caller's
/// <see cref="ICrumbExecutionContextProvider"/> gives the one of the running context, as the default one does.
/// </para>
/// <para>
/// The context follows the code across its awaits and into the tasks it starts, which keep it after the crumb ends.
/// It does not reach a called crumb by itself: the host gives each run a context of its own, so crumbs that run at the same
/// time never see each other's context.
/// </para>
/// <para>
/// A value set in an <see langword="async"/> method lasts until that method returns, and one set in a synchronous
/// method until the <see cref="Scope"/> is disposed, so <see cref="Enter"/> is always used with <see langword="using"/>.
/// </para>
/// </remarks>
public static class RunningCrumbContext
{
    private static readonly AsyncLocal<ICrumbExecutionContext?> Context = new();

    /// <summary>Gets the running context, or <see langword="null"/> outside a crumb.</summary>
    public static ICrumbExecutionContext? Current => Context.Value;

    /// <summary>Makes <paramref name="context"/> the running one until the returned scope is disposed.</summary>
    public static Scope Enter(ICrumbExecutionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var previous = Context.Value;
        Context.Value = context;
        return new Scope(previous);
    }

    /// <summary>
    /// Restores, when disposed, the context that was running before <see cref="Enter"/>, also when a scope entered inside it
    /// was never disposed. Dispose it in the flow that entered it, and after the scopes inside it. A second time does nothing.
    /// </summary>
    public sealed class Scope : IDisposable
    {
        private readonly ICrumbExecutionContext? _previous;
        private bool _isDisposed;

        internal Scope(ICrumbExecutionContext? previous)
        {
            _previous = previous;
        }

        public void Dispose()
        {
            if (_isDisposed)
            {
                return;
            }

            _isDisposed = true;
            Context.Value = _previous;
        }
    }
}
