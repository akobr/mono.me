namespace _42.Crumble.Runtime.Orleans.IntegrationTests;

/// <summary>A middleware that remembers, for the crumb that runs, the execution context the runtime gives it.</summary>
public sealed class RecordingMiddlewaresProvider : IMiddlewaresProvider
{
    private static readonly AsyncLocal<ICrumbExecutionContext?> Current = new();

    /// <summary>The execution context of the crumb that runs in this asynchronous flow, as its middleware got it.</summary>
    public static ICrumbExecutionContext? PipelineContext => Current.Value;

    public IMiddleware GetChainOfMiddlewares(Func<ICrumbInnerExecutionContext, Task> lastMiddleware)
    {
        return new Recorder(lastMiddleware);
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
