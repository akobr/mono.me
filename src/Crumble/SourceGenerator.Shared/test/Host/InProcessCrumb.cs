namespace _42.Crumble.InProcess;

/// <summary>What the generator of this host writes for each crumb: its types, and how it runs.</summary>
/// <param name="InputType">The type of the input, or <see langword="null"/> for a crumb without one.</param>
/// <param name="OutputType">The type of the output, or <see langword="null"/> for a crumb without one.</param>
/// <param name="Run">Runs the crumb under a context that belongs to this run.</param>
public sealed record InProcessCrumb(
    Type? InputType,
    Type? OutputType,
    Func<ICrumbExecutorFactory, object?, ICrumbExecutionContext, Task<object?>> Run)
{
    public static InProcessCrumb Create(Func<ICrumbExecutorFactory, ICrumbExecutionContext, Task> run)
    {
        return new InProcessCrumb(null, null, async (executorFactory, _, context) =>
        {
            await run(executorFactory, context);
            return null;
        });
    }

    public static InProcessCrumb Create<TInput>(Func<ICrumbExecutorFactory, TInput, ICrumbExecutionContext, Task> run)
    {
        return new InProcessCrumb(typeof(TInput), null, async (executorFactory, input, context) =>
        {
            await run(executorFactory, (TInput)input!, context);
            return null;
        });
    }

    public static InProcessCrumb CreateWithOutput<TOutput>(Func<ICrumbExecutorFactory, ICrumbExecutionContext, Task<TOutput>> run)
    {
        return new InProcessCrumb(null, typeof(TOutput), async (executorFactory, _, context) => await run(executorFactory, context));
    }

    public static InProcessCrumb CreateWithOutput<TInput, TOutput>(Func<ICrumbExecutorFactory, TInput, ICrumbExecutionContext, Task<TOutput>> run)
    {
        return new InProcessCrumb(typeof(TInput), typeof(TOutput), async (executorFactory, input, context) => await run(executorFactory, (TInput)input!, context));
    }
}
