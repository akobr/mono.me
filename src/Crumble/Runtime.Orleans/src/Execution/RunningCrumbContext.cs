namespace _42.Crumble;

/// <summary>
/// The execution context of the crumb that runs in the current asynchronous flow. <see cref="CrumbExecutor"/> makes a
/// crumb's context the running one while it creates the crumb and while it runs the middleware and the crumb.
/// </summary>
/// <remarks>
/// <para>
/// The context follows the crumb across its awaits and into the tasks it starts, which keep it after the crumb ends.
/// It never crosses a grain call: Orleans runs each activation in a flow of its own, so a called grain starts outside
/// any crumb, and crumbs that run at the same time never see each other's context.
/// </para>
/// <para>
/// A value set in an <see langword="async"/> method lasts until that method returns, and one set in a synchronous
/// method until the <see cref="Scope"/> is disposed, so <see cref="Enter"/> is always used with <see langword="using"/>.
/// </para>
/// </remarks>
internal static class RunningCrumbContext
{
    private static readonly AsyncLocal<ICrumbExecutionContext?> Context = new();

    /// <summary>Gets the context of the running crumb, or <see langword="null"/> outside a crumb.</summary>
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
    /// Restores, when disposed, the context that was running before <see cref="Enter"/>. Dispose it once, in the flow
    /// that entered it, after the scopes entered inside it: it restores without checking what is running.
    /// </summary>
    internal readonly struct Scope(ICrumbExecutionContext? previous) : IDisposable
    {
        public void Dispose()
        {
            Context.Value = previous;
        }
    }
}
