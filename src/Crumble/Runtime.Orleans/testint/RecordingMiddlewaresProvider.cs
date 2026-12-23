namespace _42.Crumble.Runtime.Orleans.IntegrationTests;

/// <summary>
/// A middleware that remembers, for the crumb that runs, the execution context the runtime gives it. A crumb whose
/// context has the flag <see cref="BrokenFlag"/> gets none.
/// </summary>
public sealed class RecordingMiddlewaresProvider(ICrumbExecutionContextProvider contextProvider) : IMiddlewaresProvider
{
    public const string BrokenFlag = "broken-middleware";

    private static readonly AsyncLocal<ICrumbExecutionContext?> Current = new();

    /// <summary>The execution context of the crumb that runs in this asynchronous flow, as its middleware got it.</summary>
    public static ICrumbExecutionContext? PipelineContext => Current.Value;

    public IMiddleware GetChainOfMiddlewares(Func<ICrumbInnerExecutionContext, Task> lastMiddleware)
    {
        return contextProvider.GetExecutionContext().Flags.Contains(BrokenFlag)
            ? throw new InvalidOperationException("This middleware cannot be created.")
            : new Recorder(lastMiddleware);
    }

    private sealed class Recorder(Func<ICrumbInnerExecutionContext, Task> crumb) : IMiddleware
    {
        public IMiddleware SetNext(IMiddleware middleware) => this;

        public Task Process(ICrumbInnerExecutionContext context)
        {
            Current.Value = context.ExecutionContext;
            return crumb(context);
        }
    }
}
