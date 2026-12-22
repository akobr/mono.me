using Orleans;

namespace _42.Crumble;

public interface ICrumbExecutor : IAsyncDisposable, IDisposable
{
    /// <summary>Creates the context of the crumb that <paramref name="crumbGrain"/> is about to run.</summary>
    /// <param name="crumbGrain">The grain, whose key is the context key.</param>
    /// <param name="executionId">The id its caller already knows, or <see langword="null"/> for a new one.</param>
    ICrumbExecutionContext PrepareExecutionContext(Grain crumbGrain, Guid? executionId = null);

    TCrumbInstance CreateCrumbInstance<TCrumbInstance>();

    Task ExecuteCrumbWithMiddlewares(ICrumbInnerExecutionContext context, Func<Task> crumbAction);
}
