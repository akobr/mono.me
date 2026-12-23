namespace _42.Crumble.Runtime.Orleans.IntegrationTests;

/// <summary>
/// Creates default tracers. In a crumb whose context has the flag <see cref="FlagOf"/> of a method, that method of the
/// tracer throws instead of doing its work.
/// </summary>
public sealed class BreakableTracerFactory(IServiceProvider services, ICrumbExecutionContextProvider contextProvider) : ICrumbTracerFactory
{
    public const string Message = "This tracer is broken.";

    public static string FlagOf(string method) => $"broken-tracer-{method}";

    public ICrumbTracer CreateLogger()
    {
        return new Tracer(new DefaultCrumbTracerFactory(services).CreateLogger(), [.. contextProvider.GetExecutionContext().Flags]);
    }

    private sealed class Tracer(ICrumbTracer tracer, string[] flags) : ICrumbTracer
    {
        private bool _isDisposed;

        public void LogBeforeCrumbExecution(ICrumbInnerExecutionContext context)
        {
            ThrowIfBroken(nameof(LogBeforeCrumbExecution));
            tracer.LogBeforeCrumbExecution(context);
        }

        public void LogAfterCrumbExecution(ICrumbInnerExecutionContext context)
        {
            ThrowIfBroken(nameof(LogAfterCrumbExecution));
            tracer.LogAfterCrumbExecution(context);
        }

        public Task LogBeforeMiddlewaresAsync(ICrumbInnerExecutionContext context)
        {
            ThrowIfBroken(nameof(LogBeforeMiddlewaresAsync));
            return tracer.LogBeforeMiddlewaresAsync(context);
        }

        public Task LogAfterMiddlewaresAsync(ICrumbInnerExecutionContext context)
        {
            ThrowIfBroken(nameof(LogAfterMiddlewaresAsync));
            return tracer.LogAfterMiddlewaresAsync(context);
        }

        public void LogException(Exception exception, ICrumbInnerExecutionContext context)
        {
            ThrowIfBroken(nameof(LogException));
            tracer.LogException(exception, context);
        }

        public void Dispose()
        {
            if (_isDisposed)
            {
                return; // the executor disposes the tracer, and then the scope of the crumb does
            }

            _isDisposed = true;
            ThrowIfBroken(nameof(Dispose));
            tracer.Dispose();
        }

        private void ThrowIfBroken(string method)
        {
            if (flags.Contains(FlagOf(method), StringComparer.Ordinal))
            {
                throw new InvalidOperationException(Message);
            }
        }
    }
}
