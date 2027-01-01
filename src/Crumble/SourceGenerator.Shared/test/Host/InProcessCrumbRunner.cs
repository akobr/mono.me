using Microsoft.Extensions.Options;

namespace _42.Crumble.InProcess;

/// <summary>Finds a crumb by its key and runs it in this process, each time under a context of its own.</summary>
public sealed class InProcessCrumbRunner(ICrumbExecutorFactory executorFactory, IOptions<InProcessCrumbOptions> options)
{
    /// <param name="crumbKey">The key of the crumb.</param>
    /// <param name="inputType">The type of the input that the caller has, or <see langword="null"/> without one.</param>
    /// <param name="outputType">The type that the caller wants, or <see langword="null"/> when it drops the output.</param>
    public InProcessCrumb Find(string crumbKey, Type? inputType, Type? outputType)
    {
        if (!options.Value.Crumbs.TryGetValue(crumbKey, out var crumb))
        {
            throw new KeyNotFoundException($"No crumb is registered under the key '{crumbKey}'.");
        }

        var takesInput = inputType is null ? crumb.InputType is null : crumb.InputType?.IsAssignableFrom(inputType) is true;
        var givesOutput = outputType is null || outputType == crumb.OutputType;

        return takesInput && givesOutput
            ? crumb
            : throw new InvalidCastException($"The crumb '{crumbKey}' does not take this input or does not return this output.");
    }

    /// <summary>
    /// Runs a crumb under the key that <paramref name="contextProvider"/> gives, with a copy of the flags and properties of
    /// the running context. The copy is made before this method returns, so the caller can go on with its own.
    /// </summary>
    public Task<object?> Run(InProcessCrumb crumb, object? input, ICrumbExecutionContextProvider? contextProvider, Guid executionId)
    {
        var context = new CrumbExecutionContext
        {
            Id = executionId,
            ContextKey = contextProvider?.ContextKey ?? CrumbExecutionContext.DefaultContextKey,
        };

        if (RunningCrumbContext.Current is { } caller)
        {
            context.Flags.UnionWith(caller.Flags);

            foreach (var (name, value) in caller.Properties)
            {
                context.Properties.Add(name, value);
            }
        }

        // another thread, so that a crumb that is only started does not hold up its caller until its first await
        return Task.Run(() => crumb.Run(executorFactory, input, context));
    }
}
