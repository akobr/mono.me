using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace _42.Crumble.Runtime.Orleans.UnitTests;

/// <summary>
/// One run of a crumb by the real executor, as a generated grain does it, with the services an application would register.
/// </summary>
internal sealed class CrumbRun
{
    public const string CrumbKey = "Tests.Crumb";

    private readonly IServiceCollection _services = new ServiceCollection();

    public ErrorLog Log { get; } = new();

    public CrumbInnerExecutionContext Context { get; } = new()
    {
        CrumbKey = CrumbKey,
        ExecutionContext = new OrleansCrumbExecutionContext { ContextKey = "tenant-a" },
        Settings = new CrumbExecutionSetting(),
    };

    public CrumbRun With<TService>(TService service)
        where TService : class
    {
        _services.AddSingleton(service);
        return this;
    }

    public CrumbRun WithTracer(Func<IServiceProvider, ICrumbTracer> tracer)
    {
        _services.AddScoped(tracer);
        return this;
    }

    /// <summary>Puts a middleware around the crumb, which it runs by calling its argument.</summary>
    public CrumbRun WithMiddleware(Func<Func<Task>, Task> middleware) => With<IMiddlewaresProvider>(new SingleMiddleware(middleware));

    public Task ExecuteAsync(Action crumb)
    {
        return ExecuteAsync(() =>
        {
            crumb();
            return Task.CompletedTask;
        });
    }

    public async Task ExecuteAsync(Func<Task> crumb)
    {
        await using var provider = _services
            .AddSingleton<ILoggerProvider>(Log)
            .AddLogging()
            .AddCrumble()
            .BuildServiceProvider();
        await using var executor = new CrumbExecutor(provider.CreateAsyncScope());

        await executor.ExecuteCrumbWithMiddlewares(Context, crumb);
    }

    private sealed class SingleMiddleware(Func<Func<Task>, Task> middleware) : IMiddlewaresProvider
    {
        public IMiddleware GetChainOfMiddlewares(Func<ICrumbInnerExecutionContext, Task> lastMiddleware)
        {
            return new FuncMiddleware(context => middleware(() => lastMiddleware(context)));
        }
    }
}
