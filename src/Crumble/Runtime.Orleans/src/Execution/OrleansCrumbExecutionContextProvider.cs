namespace _42.Crumble;

/// <summary>
/// The provider of a silo and of a client. Outside a running crumb, such as in a grain that is not a crumb, a new context has
/// the flags and properties of the current Orleans request context.
/// </summary>
public class OrleansCrumbExecutionContextProvider : RunningCrumbExecutionContextProvider
{
    protected override ICrumbExecutionContext CreateContext()
    {
        var context = OrleansCrumbExecutionContext.FromRequestContext();
        context.ContextKey = GetContextKey() ?? CrumbExecutionContext.DefaultContextKey;
        return context;
    }
}
