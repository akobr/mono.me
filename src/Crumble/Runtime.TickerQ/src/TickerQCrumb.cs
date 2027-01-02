namespace _42.Crumble;

/// <summary>A crumb as the source generator describes it for this host: its types, and how it runs.</summary>
public sealed class TickerQCrumb
{
    private TickerQCrumb(
        Type? inputType,
        Type? outputType,
        bool isSingleAndSynchronized,
        Func<ICrumbExecutorFactory, object?, ICrumbExecutionContext, Task<object?>> run)
    {
        InputType = inputType;
        OutputType = outputType;
        IsSingleAndSynchronized = isSingleAndSynchronized;
        Run = run;
    }

    /// <summary>The type of the input, or <see langword="null"/> for a crumb without one.</summary>
    public Type? InputType { get; }

    /// <summary>The type of the output, or <see langword="null"/> for a crumb without one.</summary>
    public Type? OutputType { get; }

    /// <summary>Whether the runs under one context key come one after the other.</summary>
    public bool IsSingleAndSynchronized { get; }

    /// <summary>Runs the crumb under a context that belongs to this run.</summary>
    internal Func<ICrumbExecutorFactory, object?, ICrumbExecutionContext, Task<object?>> Run { get; }

    public static TickerQCrumb Create(
        Func<ICrumbExecutorFactory, ICrumbExecutionContext, Task> run,
        bool isSingleAndSynchronized)
    {
        return new TickerQCrumb(null, null, isSingleAndSynchronized, async (executorFactory, _, context) =>
        {
            await run(executorFactory, context);
            return null;
        });
    }

    public static TickerQCrumb Create<TInput>(
        Func<ICrumbExecutorFactory, TInput, ICrumbExecutionContext, Task> run,
        bool isSingleAndSynchronized)
    {
        return new TickerQCrumb(typeof(TInput), null, isSingleAndSynchronized, async (executorFactory, input, context) =>
        {
            await run(executorFactory, (TInput)input!, context);
            return null;
        });
    }

    public static TickerQCrumb CreateWithOutput<TOutput>(
        Func<ICrumbExecutorFactory, ICrumbExecutionContext, Task<TOutput>> run,
        bool isSingleAndSynchronized)
    {
        return new TickerQCrumb(
            null,
            typeof(TOutput),
            isSingleAndSynchronized,
            async (executorFactory, _, context) => await run(executorFactory, context));
    }

    public static TickerQCrumb CreateWithOutput<TInput, TOutput>(
        Func<ICrumbExecutorFactory, TInput, ICrumbExecutionContext, Task<TOutput>> run,
        bool isSingleAndSynchronized)
    {
        return new TickerQCrumb(
            typeof(TInput),
            typeof(TOutput),
            isSingleAndSynchronized,
            async (executorFactory, input, context) => await run(executorFactory, (TInput)input!, context));
    }
}
