using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Middleware;
using Microsoft.Extensions.DependencyInjection;

namespace _42.Platform.Storyteller.Api.Functions.UnitTests;

// The worker's builder as Program.cs gets it: keeps the registered middlewares in their order, and builds the pipeline of
// them around a function. UseMiddleware<T> adds T to the services and then uses it, so the last service names it.
internal sealed class TestWorkerApplicationBuilder(IServiceCollection services) : IFunctionsWorkerApplicationBuilder
{
    private readonly List<(Type Type, Func<FunctionExecutionDelegate, FunctionExecutionDelegate> Use)> _middlewares = [];

    public IServiceCollection Services => services;

    public IReadOnlyList<Type> Middlewares => [.. _middlewares.Select(middleware => middleware.Type)];

    public IFunctionsWorkerApplicationBuilder Use(Func<FunctionExecutionDelegate, FunctionExecutionDelegate> middleware)
    {
        _middlewares.Add((services[^1].ServiceType, middleware));
        return this;
    }

    // The pipeline around the function; a test of what stands behind a middleware leaves that one out.
    public FunctionExecutionDelegate Build(FunctionExecutionDelegate function, Type? without = null)
    {
        return _middlewares
            .Where(middleware => middleware.Type != without)
            .Reverse()
            .Aggregate(function, (next, middleware) => middleware.Use(next));
    }
}
